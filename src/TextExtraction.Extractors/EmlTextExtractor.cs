using System.Text;
using MimeKit;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>
/// Email messages (.eml) as one segment: the subject and the people involved, the body, then the
/// names of the attachments. The plain-text body is preferred; an HTML-only body is reduced to its
/// visible text. Forwarded messages attached to the message are read the same way. Attachments are
/// named, not opened.
/// </summary>
public sealed class EmlTextExtractor : ITextExtractor
{
    private const int ProbeBytes = 8 * 1024;
    private const int MaxNestedMessages = 10;

    private static readonly string[] KnownHeaders =
    [
        "from:", "to:", "subject:", "date:", "received:", "message-id:", "mime-version:", "return-path:", "delivered-to:", "content-type:",
    ];

    public string FormatId => "email";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".eml"];

    public DetectionMode Detection => DetectionMode.Extension;

    /// <summary>A message has no signature; it is text that opens with a header block.</summary>
    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct)
    {
        if (!ContentProbe.LooksLikeText(content))
        {
            return ValueTask.FromResult(false);
        }

        var head = Encoding.Latin1.GetString(ContentProbe.ReadHead(content, ProbeBytes)).TrimStart('﻿', 'ï', '»', '¿');
        var first = true;
        var known = false;
        foreach (var line in head.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length == 0)
            {
                if (first)
                {
                    continue;
                }

                break;
            }

            // The first line must be a header field ("Name: value") or an mbox separator.
            if (first && !trimmed.StartsWith("From ", StringComparison.Ordinal) && !IsHeaderField(trimmed))
            {
                return ValueTask.FromResult(false);
            }

            first = false;
            known |= KnownHeaders.Any(h => trimmed.StartsWith(h, StringComparison.OrdinalIgnoreCase));
        }

        return ValueTask.FromResult(known);
    }

    public Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            content.Position = 0;

            // Attachment bodies stay in the file instead of being copied into memory.
            using var message = MimeMessage.Load(ParserOptions.Default, content, MimeContentStorage.Source, ct);
            var warnings = new List<string>();
            var writer = new MessageWriter(options, warnings, ct);
            writer.Message(message, depth: 0);
            if (writer.LimitReached && !warnings.Contains(ExtractorSupport.LimitWarning(options.MaxExtractedChars)))
            {
                // An HTML body that passed the limit has already said so.
                warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
            }

            var sender = message.From.Mailboxes.FirstOrDefault();
            var metadata = new DocumentMetadata(
                ExtractorSupport.NullIfBlank(message.Subject),
                ExtractorSupport.NullIfBlank(sender?.Name) ?? ExtractorSupport.NullIfBlank(sender?.Address),
                message.Date == DateTimeOffset.MinValue ? null : message.Date.ToUniversalTime(),
                null, null);
            return Task.FromResult(new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, writer.ToString())], metadata, warnings));
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }

    private static bool IsHeaderField(string line)
    {
        var colon = line.IndexOf(':');
        return colon > 0 && line.AsSpan(0, colon).IndexOfAnyExceptInRange('!', '~') < 0;
    }

    private sealed class MessageWriter(ExtractionOptions options, List<string> warnings, CancellationToken ct)
    {
        private readonly StringBuilder _sb = new();
        private bool _encryptedNoted;

        public bool LimitReached => _sb.Length > options.MaxExtractedChars;

        public void Message(MimeMessage message, int depth)
        {
            ct.ThrowIfCancellationRequested();
            Paragraph();
            Header("Subject", message.Subject);
            Header("From", message.From.ToString());
            Header("To", message.To.ToString());
            Header("Cc", message.Cc.ToString());
            Header("Bcc", message.Bcc.ToString());

            var attachments = new List<string>();
            if (message.Body is { } body)
            {
                Entity(body, attachments, depth);
            }

            if (attachments.Count > 0 && !LimitReached)
            {
                Paragraph();
                _sb.Append("Attachments: ").AppendJoin(", ", attachments).Append('\n');
            }
        }

        public override string ToString() => _sb.ToString();

        private void Entity(MimeEntity entity, List<string> attachments, int depth)
        {
            if (LimitReached)
            {
                return;
            }

            switch (entity)
            {
                case MultipartAlternative alternative:
                    // The same content in several forms: plain text if there is one, else HTML, else the richest form.
                    var texts = alternative.OfType<TextPart>().Where(t => !t.IsAttachment).ToArray();
                    var chosen = texts.FirstOrDefault(t => t.IsPlain) ?? texts.LastOrDefault(t => t.IsHtml) ?? alternative.LastOrDefault();
                    if (chosen is not null)
                    {
                        Entity(chosen, attachments, depth);
                    }

                    break;

                case Multipart multipart:
                    if (multipart.ContentType.IsMimeType("multipart", "encrypted"))
                    {
                        NoteEncrypted();
                        break;
                    }

                    foreach (var child in multipart)
                    {
                        Entity(child, attachments, depth);
                    }

                    break;

                case MessagePart { Message: { } inner }:
                    if (depth < MaxNestedMessages)
                    {
                        Message(inner, depth + 1);
                    }

                    break;

                case TextPart text when !text.IsAttachment && (text.IsPlain || text.IsHtml):
                    Paragraph();
                    _sb.Append(text.IsHtml ? HtmlTextExtractor.VisibleText(text.Text, options, warnings, ct) : text.Text);
                    break;

                case MimePart part:
                    if (part.ContentType.IsMimeType("application", "pkcs7-mime") || part.ContentType.IsMimeType("application", "x-pkcs7-mime"))
                    {
                        NoteEncrypted();
                    }
                    else if (ExtractorSupport.NullIfBlank(part.FileName) is { } name && !IsEmbeddedResource(part))
                    {
                        attachments.Add(name);
                    }

                    break;
            }
        }

        /// <summary>A picture or other resource the HTML body refers to by content id: part of the body's look, not an attachment.</summary>
        private static bool IsEmbeddedResource(MimePart part) =>
            !part.IsAttachment && !string.IsNullOrEmpty(part.ContentId) && part.ContentDisposition is not null;

        private void NoteEncrypted()
        {
            if (!_encryptedNoted)
            {
                _encryptedNoted = true;
                warnings.Add("The message body is encrypted and was not read.");
            }
        }

        private void Header(string name, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                _sb.Append(name).Append(": ").Append(value.Trim()).Append('\n');
            }
        }

        /// <summary>Starts a new block, separated from the text before it by a blank line.</summary>
        private void Paragraph()
        {
            if (_sb.Length == 0)
            {
                return;
            }

            if (_sb[^1] != '\n')
            {
                _sb.Append('\n');
            }

            if (_sb.Length < 2 || _sb[^2] != '\n')
            {
                _sb.Append('\n');
            }
        }
    }
}
