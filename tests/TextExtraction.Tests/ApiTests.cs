using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TextExtraction.Core;
using TextExtraction.Tests.Fixtures;

namespace TextExtraction.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly ApiHost _api = new();

    public void Dispose() => _api.Dispose();

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {(int)status} {code} but got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("type").GetString()));
    }

    private async Task AssertProblemAsync(byte[] content, string? fileName, HttpStatusCode status, string code)
    {
        using var form = ApiHost.Upload(content, fileName);
        using var response = await _api.CreateClient().PostAsync("/v1/extract", form);
        await AssertProblemAsync(response, status, code);
        Assert.Empty(_api.Temp.Files);
    }

    // ---------- Success ----------

    public static TheoryData<string, string, int> NormalFiles => new()
    {
        { "pdf", "contract.pdf", 3 }, { "word", "report.docx", 1 }, { "excel", "sales.xlsx", 3 }, { "excel-legacy", "sales.xls", 3 }, { "powerpoint", "deck.pptx", 3 }, { "opendocument-text", "report.odt", 1 }, { "opendocument-spreadsheet", "sales.ods", 3 }, { "opendocument-presentation", "deck.odp", 3 }, { "email", "message.eml", 1 }, { "csv", "people.csv", 1 },
        { "html", "menu.html", 1 }, { "xml", "catalog.xml", 1 }, { "text", "notes.txt", 1 },
    };

    [Theory]
    [MemberData(nameof(NormalFiles))]
    public async Task Extract_returns_the_documented_response_for_each_format(string format, string fileName, int segmentCount)
    {
        var content = Samples.ByFormat[format][0];
        var (response, body) = await _api.ExtractAsync(content, fileName, includeSegments: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("succeeded", body.GetProperty("status").GetString());
        Assert.Equal(format, body.GetProperty("format").GetString());
        Assert.Equal(fileName, body.GetProperty("fileName").GetString());
        Assert.Equal(content.Length, body.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)), body.GetProperty("sha256").GetString());
        var text = body.GetProperty("text").GetString()!;
        Assert.NotEmpty(text);
        Assert.Equal(text.Length, body.GetProperty("charCount").GetInt32());
        Assert.False(body.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Object, body.GetProperty("metadata").ValueKind);
        Assert.Equal(JsonValueKind.Array, body.GetProperty("warnings").ValueKind);
        Assert.True(body.GetProperty("durationMs").GetInt64() >= 0);

        var segments = body.GetProperty("segments").EnumerateArray().ToArray();
        Assert.Equal(segmentCount, segments.Length);
        Assert.Equal(Enumerable.Range(1, segmentCount), segments.Select(s => s.GetProperty("index").GetInt32()));
        Assert.Empty(_api.Temp.Files);
    }

    [Fact]
    public async Task Extract_serializes_metadata_segments_and_enums_as_documented()
    {
        var (_, pdf) = await _api.ExtractAsync(Samples.PdfNormal, "contract.pdf", includeSegments: true);
        Assert.Equal(
            """{"title":"Master Services Agreement","author":"Jane Doe","createdUtc":"2026-03-02T14:11:09Z","modifiedUtc":"2026-03-04T09:30:00Z","pageCount":3}""",
            pdf.GetProperty("metadata").GetRawText());
        Assert.Equal(
            """{"kind":"page","index":1,"label":null,"text":"Master Services Agreement\nThis is the first page of the contract."}""",
            pdf.GetProperty("segments")[0].GetRawText());

        var (_, xlsx) = await _api.ExtractAsync(Samples.XlsxNormal, "sales.xlsx", includeSegments: true);
        Assert.Equal("sheet", xlsx.GetProperty("segments")[1].GetProperty("kind").GetString());
        Assert.Equal("Notes", xlsx.GetProperty("segments")[1].GetProperty("label").GetString());

        var (_, pptx) = await _api.ExtractAsync(Samples.PptxNormal, "deck.pptx", includeSegments: true);
        Assert.Equal("slide", pptx.GetProperty("segments")[1].GetProperty("kind").GetString());
        Assert.Equal(2, pptx.GetProperty("segments")[1].GetProperty("index").GetInt32());
        Assert.Equal("Results", pptx.GetProperty("segments")[1].GetProperty("label").GetString());

        var (_, text) = await _api.ExtractAsync(Samples.TextUtf8, "notes.txt", includeSegments: true);
        Assert.Equal("document", text.GetProperty("segments")[0].GetProperty("kind").GetString());
        Assert.Equal("""{"title":null,"author":null,"createdUtc":null,"modifiedUtc":null,"pageCount":null}""", text.GetProperty("metadata").GetRawText());
    }

    [Fact]
    public async Task Segments_are_omitted_unless_requested()
    {
        var (_, without) = await _api.ExtractAsync(Samples.PdfNormal, "contract.pdf");
        Assert.False(without.TryGetProperty("segments", out _));

        using var form = ApiHost.Upload(Samples.PdfNormal, "contract.pdf");
        var defaulted = JsonDocument.Parse(await (await _api.CreateClient().PostAsync("/v1/extract", form)).Content.ReadAsStringAsync());
        Assert.False(defaulted.RootElement.TryGetProperty("segments", out _));
    }

    public static TheoryData<string, string> NonAsciiFiles => new()
    {
        { "pdf", "u.pdf" }, { "word", "u.docx" }, { "powerpoint", "u.pptx" }, { "opendocument-text", "u.odt" }, { "opendocument-presentation", "u.odp" }, { "email", "u.eml" }, { "html", "u.html" }, { "xml", "u.xml" }, { "text", "u.txt" },
    };

    [Theory]
    [MemberData(nameof(NonAsciiFiles))]
    public async Task Non_ascii_text_arrives_unchanged(string format, string fileName)
    {
        var (response, body) = await _api.ExtractAsync(Samples.ByFormat[format][1], fileName);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Samples.NonAscii, body.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Non_ascii_text_in_a_workbook_and_in_the_file_name_arrives_unchanged()
    {
        var (response, body) = await _api.ExtractAsync(Samples.XlsxNormal, "\u00DCbersicht \u65E5\u672C.xlsx");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Samples.NonAscii, body.GetProperty("text").GetString());
        Assert.Equal("\u00DCbersicht \u65E5\u672C.xlsx", body.GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task Excel_output_has_cached_results_iso_dates_and_sheet_names_and_xlsm_matches_xlsx()
    {
        var (_, xlsx) = await _api.ExtractAsync(Samples.XlsxNormal, "sales.xlsx");
        var (response, xlsm) = await _api.ExtractAsync(Samples.XlsmWithMacro, "sales.xlsm");
        var text = xlsx.GetProperty("text").GetString()!;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("excel", xlsm.GetProperty("format").GetString());
        Assert.Equal(text, xlsm.GetProperty("text").GetString());
        Assert.StartsWith("Sales\nRegion\tDate", text);
        Assert.Contains("2026-03-02\t1234567\t1234.5\tTRUE", text);
        Assert.Contains("2026-03-04 14:30:00", text);
        Assert.Contains("Total\t1234579\tDONE", text);
        Assert.Contains("\n\nNotes\n", text);
        Assert.DoesNotContain("SUM(", text);
    }

    [Fact]
    public async Task Word_output_follows_tracked_changes_and_includes_notes_headers_and_text_boxes()
    {
        var (_, body) = await _api.ExtractAsync(Samples.DocxNormal, "report.docx");
        var text = body.GetProperty("text").GetString()!;
        Assert.Contains("The price is 250 dollars.", text);
        Assert.DoesNotContain("100", text);
        Assert.Contains("Footnote text here", text);
        Assert.Contains("Confidential header", text);
        Assert.Contains("Text box content", text);
    }

    [Fact]
    public async Task Html_output_is_visible_text_only_and_malformed_pages_still_succeed()
    {
        var (_, body) = await _api.ExtractAsync(Samples.HtmlNormal, "menu.html");
        var text = body.GetProperty("text").GetString()!;
        Assert.Contains("Fish & chips cost \u00A35", text);
        Assert.Contains("A red bicycle", text);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("http", text);

        var (response, malformed) = await _api.ExtractAsync(Samples.HtmlMalformed, "broken.html");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("succeeded", malformed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Detection_follows_content_not_extension()
    {
        var (response, body) = await _api.ExtractAsync(Samples.PdfNormal, "report.txt");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("pdf", body.GetProperty("format").GetString());
        Assert.Single(body.GetProperty("warnings").EnumerateArray());

        var (unnamed, unnamedBody) = await _api.ExtractAsync(Samples.PdfNormal, fileName: null);
        Assert.Equal(HttpStatusCode.OK, unnamed.StatusCode);
        Assert.Equal(JsonValueKind.Null, unnamedBody.GetProperty("fileName").ValueKind);

        var (withPath, withPathBody) = await _api.ExtractAsync(Samples.TextUtf8, @"C:\Users\someone\notes.txt");
        Assert.Equal(HttpStatusCode.OK, withPath.StatusCode);
        Assert.Equal("notes.txt", withPathBody.GetProperty("fileName").GetString());
    }

    [Fact]
    public async Task Files_without_text_still_return_200()
    {
        var (response, scan) = await _api.ExtractAsync(Samples.PdfImageOnly, "scan.pdf");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("needs_ocr", scan.GetProperty("status").GetString());
        Assert.Equal(string.Empty, scan.GetProperty("text").GetString());

        foreach (var (content, name) in new[] { (Samples.PdfEmpty, "e.pdf"), (Samples.DocxEmpty, "e.docx"), (Samples.XlsxEmpty, "e.xlsx"), (Samples.HtmlEmpty, "e.html") })
        {
            var (emptyResponse, empty) = await _api.ExtractAsync(content, name);
            Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
            Assert.Equal("empty", empty.GetProperty("status").GetString());
            Assert.Equal(string.Empty, empty.GetProperty("text").GetString());
            Assert.Equal(0, empty.GetProperty("charCount").GetInt32());
        }
    }

    [Fact]
    public async Task Same_file_twice_returns_identical_text_and_hash()
    {
        foreach (var (format, fileName, _) in NormalFiles.Select(r => ((string)r[0], (string)r[1], 0)))
        {
            var (_, first) = await _api.ExtractAsync(Samples.ByFormat[format][0], fileName);
            var (_, second) = await _api.ExtractAsync(Samples.ByFormat[format][0], fileName);
            Assert.Equal(first.GetProperty("text").GetRawText(), second.GetProperty("text").GetRawText());
            Assert.Equal(first.GetProperty("sha256").GetString(), second.GetProperty("sha256").GetString());
        }
    }

    // ---------- Failures ----------

    [Fact]
    public async Task Missing_file_cases_return_400()
    {
        var client = _api.CreateClient();

        await AssertProblemAsync(await client.PostAsync("/v1/extract", null), HttpStatusCode.BadRequest, "missing_file");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", new StringContent("{}", Encoding.UTF8, "application/json")), HttpStatusCode.BadRequest, "missing_file");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", new MultipartFormDataContent()), HttpStatusCode.BadRequest, "missing_file");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", ApiHost.Upload(Samples.TextUtf8, "notes.txt", partName: "document")), HttpStatusCode.BadRequest, "missing_file");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", ApiHost.Upload([], "empty.txt")), HttpStatusCode.BadRequest, "missing_file");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", ApiHost.Upload([], "empty.pdf")), HttpStatusCode.BadRequest, "missing_file");

        var two = ApiHost.Upload(Samples.TextUtf8, "one.txt");
        two.Add(new ByteArrayContent(Samples.TextUtf8), "file", "two.txt");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", two), HttpStatusCode.BadRequest, "missing_file");

        var extraField = ApiHost.Upload(Samples.TextUtf8, "one.txt");
        extraField.Add(new StringContent("value"), "comment");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", extraField), HttpStatusCode.BadRequest, "missing_file");

        var garbled = new ByteArrayContent("this is not a multipart body"u8.ToArray());
        garbled.Headers.ContentType = MediaTypeHeaderValue.Parse("multipart/form-data; boundary=xyz");
        await AssertProblemAsync(await client.PostAsync("/v1/extract", garbled), HttpStatusCode.BadRequest, "missing_file");
        Assert.Empty(_api.Temp.Files);
    }

    [Fact]
    public async Task Unsupported_content_returns_415()
    {
        await AssertProblemAsync(Samples.RandomBytes, "binary.txt", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.TextUtf8, "README", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.TextUtf8, null, HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.PlainZip, "archive.docx", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.PlainZip, "archive.xlsx", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.DocxPasswordProtected, "legacy.doc", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
        await AssertProblemAsync(Samples.DocxPasswordProtected, "not-a-workbook.xls", HttpStatusCode.UnsupportedMediaType, "unsupported_file_type");
    }

    [Fact]
    public async Task Password_protected_files_return_422()
    {
        await AssertProblemAsync(Samples.PdfPasswordProtected, "locked.pdf", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.DocxPasswordProtected, "locked.docx", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.XlsxPasswordProtected, "locked.xlsx", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.XlsxPasswordProtected, "locked.xlsm", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.XlsPasswordProtected, "locked.xls", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.PptxPasswordProtected, "locked.pptx", HttpStatusCode.UnprocessableEntity, "password_protected");
        await AssertProblemAsync(Samples.OdtPasswordProtected, "locked.odt", HttpStatusCode.UnprocessableEntity, "password_protected");
    }

    [Fact]
    public async Task Corrupt_files_return_422()
    {
        await AssertProblemAsync(Samples.PdfCorrupt, "broken.pdf", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.DocxCorrupt, "broken.docx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.DocxTruncated, "truncated.docx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XlsxCorrupt, "broken.xlsx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XlsxTruncated, "truncated.xlsx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XlsCorrupt, "broken.xls", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XlsTruncated, "truncated.xls", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.PptxCorrupt, "broken.pptx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.PptxTruncated, "truncated.pptx", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.OdtCorrupt, "broken.odt", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.OdtTruncated, "truncated.odt", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XmlMalformed, "broken.xml", HttpStatusCode.UnprocessableEntity, "corrupt_file");
        await AssertProblemAsync(Samples.XmlExternalEntity(Path.Combine(Path.GetTempPath(), "does-not-matter.txt")), "xxe.xml", HttpStatusCode.UnprocessableEntity, "corrupt_file");
    }

    [Fact]
    public async Task Zip_bomb_and_page_limit_return_422_limit_exceeded()
    {
        await AssertProblemAsync(Samples.ZipBomb, "bomb.docx", HttpStatusCode.UnprocessableEntity, "limit_exceeded");

        using var api = new ApiHost(new() { ["Extraction:MaxPages"] = "2" });
        using var response = await api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(Samples.PdfNormal, "contract.pdf"));
        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "limit_exceeded");
    }

    /// <summary>
    /// Uploads over a raw socket and stops sending as soon as the server answers, the way curl does.
    /// Returns the raw response and how many bytes of the file were sent.
    /// </summary>
    private static async Task<(string Response, long FileBytesSent)> RawUploadAsync(Uri server, long fileSize, bool chunked)
    {
        const string boundary = "raw-upload-boundary";
        var preamble = Encoding.ASCII.GetBytes($"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"huge.txt\"\r\nContent-Type: text/plain\r\n\r\n");
        var epilogue = Encoding.ASCII.GetBytes($"\r\n--{boundary}--\r\n");
        var framing = chunked ? "Transfer-Encoding: chunked" : $"Content-Length: {preamble.Length + fileSize + epilogue.Length}";
        var data = new byte[16 * 1024];
        Array.Fill(data, (byte)'a');

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(server.Host, server.Port);
        var stream = tcp.GetStream();

        async Task SendAsync(byte[] bytes)
        {
            if (chunked)
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"{bytes.Length:X}\r\n"));
            }

            await stream.WriteAsync(bytes);
            if (chunked)
            {
                await stream.WriteAsync("\r\n"u8.ToArray());
            }
        }

        long sent = 0;
        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"POST /v1/extract HTTP/1.1\r\nHost: {server.Authority}\r\nContent-Type: multipart/form-data; boundary={boundary}\r\n{framing}\r\nConnection: close\r\n\r\n"));
            await SendAsync(preamble);
            while (sent < fileSize && !stream.DataAvailable)
            {
                await SendAsync(data);
                sent += data.Length;
            }
        }
        catch (IOException)
        {
            // The server stopped listening; its answer is already on the wire.
        }

        var response = new StringBuilder();
        var buffer = new byte[8192];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                response.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }
        }
        catch (IOException)
        {
        }

        return (response.ToString(), sent);
    }

    [Theory]
    [InlineData(false)]  // Content-Length declared: Kestrel's matching limit refuses the body outright
    [InlineData(true)]   // chunked: the pipeline stops once the file passes the limit
    public async Task Upload_over_the_size_limit_returns_413_before_it_is_fully_read(bool chunked)
    {
        // Over a real socket, because the in-memory test server does not model unread request bodies.
        const long limit = 64 * 1024;
        const long uploadSize = 1024L * 1024 * 1024;
        using var api = new ApiHost(new() { ["Extraction:MaxFileSizeBytes"] = limit.ToString() });
        api.UseKestrel(0);
        api.StartServer();

        var (response, sent) = await RawUploadAsync(api.CreateClient().BaseAddress!, uploadSize, chunked);

        Assert.StartsWith("HTTP/1.1 413", response);
        Assert.Contains("application/problem+json", response);
        Assert.Contains("\"code\":\"file_too_large\"", response);
        Assert.True(sent < uploadSize / 4, $"{sent} of {uploadSize} bytes were sent before the server answered.");
        Assert.Empty(await api.Temp.FilesAfterSettlingAsync());
    }

    [Fact]
    public async Task Upload_at_the_size_limit_is_accepted()
    {
        using var api = new ApiHost(new() { ["Extraction:MaxFileSizeBytes"] = Samples.TextUtf8.Length.ToString() });
        var (response, _) = await api.ExtractAsync(Samples.TextUtf8, "notes.txt");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var tooBig = await api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload([.. Samples.TextUtf8, (byte)'!'], "notes.txt"));
        await AssertProblemAsync(tooBig, HttpStatusCode.RequestEntityTooLarge, "file_too_large");
    }

    [Fact]
    public async Task Timeout_returns_422_and_leaves_no_temp_file()
    {
        var control = new SlowExtractorControl { HonorCancellation = false };
        using var api = new ApiHost(
            new() { ["Extraction:TimeoutSeconds"] = "1" },
            s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());

        using var response = await api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(SlowTextExtractor.SampleFile, "x.slow"));

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "extraction_timeout");
        Assert.Empty(api.Temp.Files);
        control.Release.Set();
    }

    [Fact]
    public async Task Full_queue_returns_503_busy_with_retry_after()
    {
        var control = new SlowExtractorControl();
        using var api = new ApiHost(
            new() { ["Extraction:MaxConcurrentExtractions"] = "1", ["Extraction:MaxQueuedExtractions"] = "0" },
            s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());
        var client = api.CreateClient();

        var running = client.PostAsync("/v1/extract", ApiHost.Upload(SlowTextExtractor.SampleFile, "x.slow"));
        await control.Started;

        using var busy = await client.PostAsync("/v1/extract", ApiHost.Upload(Samples.TextUtf8, "notes.txt"));
        await AssertProblemAsync(busy, HttpStatusCode.ServiceUnavailable, "busy");
        Assert.True(busy.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        control.Release.Set();
        Assert.Equal(HttpStatusCode.OK, (await running).StatusCode);
        Assert.Empty(api.Temp.Files);
    }

    [Fact]
    public async Task Unexpected_errors_return_500_without_leaking_details()
    {
        using var api = new ApiHost(configure: s => s.AddTextExtractor<ThrowingTextExtractor>());

        using var response = await api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(ThrowingTextExtractor.SampleFile, "x.boom"));

        await AssertProblemAsync(response, HttpStatusCode.InternalServerError, "internal_error");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(ThrowingTextExtractor.SensitiveDetail, body);
        Assert.DoesNotContain("Exception", body);
        Assert.DoesNotContain(" at ", body);
        Assert.Empty(api.Temp.Files);
    }

    [Fact]
    public async Task Error_responses_never_carry_library_messages()
    {
        using var response = await _api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(Samples.XmlMalformed, "broken.xml"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Line 1", body);
        Assert.DoesNotContain("XmlException", body);
    }

    [Fact]
    public async Task Client_disconnect_cancels_extraction_and_deletes_the_temp_file()
    {
        var control = new SlowExtractorControl();
        using var api = new ApiHost(configure: s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>());
        using var cts = new CancellationTokenSource();

        var request = api.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(SlowTextExtractor.SampleFile, "x.slow"), cts.Token);
        await control.Started;
        Assert.Single(api.Temp.Files);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Empty(await api.Temp.FilesAfterSettlingAsync());
        for (var i = 0; i < 100 && Volatile.Read(ref control.Finished) == 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(1, control.Finished);
    }

    // ---------- Other endpoints ----------

    [Fact]
    public async Task Formats_lists_the_registry()
    {
        var body = await _api.CreateClient().GetStringAsync("/v1/formats");
        Assert.Equal(
            """[{"format":"pdf","extensions":[".pdf"]},{"format":"word","extensions":[".docx",".docm",".dotx",".dotm"]},{"format":"excel","extensions":[".xlsx",".xlsm",".xlsb",".xltx",".xltm"]},{"format":"excel-legacy","extensions":[".xls"]},{"format":"powerpoint","extensions":[".pptx",".pptm",".ppsx",".ppsm",".potx",".potm"]},{"format":"opendocument-text","extensions":[".odt",".ott"]},{"format":"opendocument-spreadsheet","extensions":[".ods",".ots"]},{"format":"opendocument-presentation","extensions":[".odp",".otp"]},{"format":"html","extensions":[".html",".htm",".xhtml"]},{"format":"xml","extensions":[".xml",".svg"]},{"format":"csv","extensions":[".csv",".tsv"]},{"format":"email","extensions":[".eml"]},{"format":"text","extensions":[".txt",".md",".markdown",".rst",".log",".json",".jsonl",".yaml",".yml",".toml",".ini",".cfg",".conf"]}]""",
            body);
    }

    [Fact]
    public async Task Extensibility_a_new_format_needs_one_class_and_one_registration_line()
    {
        // NoteTextExtractor is defined in this test project; nothing under src/ knows about it.
        using var api = new ApiHost(configure: services => services.AddTextExtractor<NoteTextExtractor>());

        var (response, body) = await api.ExtractAsync(NoteTextExtractor.Sample("remember  the\r\nmilk \uFB01rst"), "todo.note", includeSegments: true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("note", body.GetProperty("format").GetString());
        Assert.Equal("remember the\nmilk first", body.GetProperty("text").GetString());
        Assert.Equal("document", body.GetProperty("segments")[0].GetProperty("kind").GetString());

        var formats = JsonDocument.Parse(await api.CreateClient().GetStringAsync("/v1/formats")).RootElement.EnumerateArray().ToArray();
        Assert.Equal(14, formats.Length);
        Assert.Equal("""{"format":"note","extensions":[".note"]}""", formats[^1].GetRawText());

        // The pipeline's limits apply to it too.
        using var limited = new ApiHost(new() { ["Extraction:MaxFileSizeBytes"] = "10" }, services => services.AddTextExtractor<NoteTextExtractor>());
        using var tooBig = await limited.CreateClient().PostAsync("/v1/extract", ApiHost.Upload(NoteTextExtractor.Sample("longer than ten bytes"), "todo.note"));
        await AssertProblemAsync(tooBig, HttpStatusCode.RequestEntityTooLarge, "file_too_large");
    }

    [Fact]
    public void Duplicate_extractor_registrations_fail_at_startup()
    {
        using var duplicateId = new ApiHost(configure: s => s.AddTextExtractor<DuplicatePdfExtractor>());
        Assert.Contains("FormatId 'pdf'", Assert.ThrowsAny<Exception>(() => duplicateId.CreateClient()).GetBaseException().Message);

        using var duplicateExtension = new ApiHost(configure: s => s.AddTextExtractor<DuplicateTxtExtractor>());
        Assert.Contains("'.txt'", Assert.ThrowsAny<Exception>(() => duplicateExtension.CreateClient()).GetBaseException().Message);
    }

    [Fact]
    public async Task Health_endpoints_report_liveness_and_readiness()
    {
        var client = _api.CreateClient();
        Assert.Equal("""{"status":"healthy"}""", await client.GetStringAsync("/health/live"));
        Assert.Equal("""{"status":"healthy"}""", await client.GetStringAsync("/health/ready"));
    }

    [Fact]
    public async Task Readiness_fails_when_the_temp_directory_is_not_writable()
    {
        // A regular file where the directory should be: nothing can be created under it.
        var blocker = Path.Combine(_api.Temp.Path, "not-a-directory");
        await File.WriteAllTextAsync(blocker, "x");
        using var api = new ApiHost(new() { ["Extraction:TempDirectory"] = Path.Combine(blocker, "tmp") });

        using var response = await api.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"status":"unhealthy"}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync("/health/live")).StatusCode);
        File.Delete(blocker);
    }
}
