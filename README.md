# Text Extraction Service

A stateless .NET 10 service: send it a file, get back its full text, normalized and ready to store in a SQL Server full-text indexed column.

It reads PDF, Word, Excel (including binary `.xlsb` and legacy `.xls`), PowerPoint, OpenDocument (`.odt`, `.ods`, `.odp`), CSV, email (`.eml`), HTML, XML and SVG, and plain text (Markdown, JSON, YAML, logs and the like). `GET /v1/formats` lists every accepted extension. It has no database, no cache and no authentication; the only disk use is a temporary copy of the upload, deleted before the response completes.

```text
TextExtraction.sln
Directory.Packages.props        exact, centrally pinned package versions
src/
  TextExtraction.Core/          contracts, pipeline, registry, normalizer, options, exceptions
  TextExtraction.Extractors/    Pdf, Docx, Xlsx, Xls, Pptx, Odt, Ods, Odp, Html, Xml, Csv, Eml and PlainText extractors
  TextExtraction.Api/           minimal API, DI wiring, health endpoints, Dockerfile
tests/
  TextExtraction.Tests/         unit tests, API tests and fixtures
```

Dependencies point one way: `Api` → `Extractors` → `Core`. `Core` references no parsing library and can be used in-process without the API (see [Using the library directly](#using-the-library-directly)).

## Run it

Requires the .NET 10 SDK.

```bash
dotnet build
dotnet test
dotnet run --project src/TextExtraction.Api          # http://localhost:5000 unless ASPNETCORE_URLS says otherwise
```

In Docker (build from the repository root; the container runs as a non-root user and listens on 8080):

```bash
docker build -f src/TextExtraction.Api/Dockerfile -t text-extraction-service .
docker run --rm -p 8080:8080 -e Extraction__TimeoutSeconds=60 text-extraction-service
```

## API

| Method and path | Purpose |
| --- | --- |
| `POST /v1/extract` | Extract and return the text of one file |
| `GET /v1/formats` | List the registered formats |
| `GET /health/live` | The process is up |
| `GET /health/ready` | The temp directory is writable and at least one extractor is registered |
| `GET /openapi/v1.json` | The OpenAPI 3.1 contract, served in every environment (there is no documentation UI) |

```bash
# Extract. The request is multipart/form-data with a single part named "file".
curl -F "file=@contract.pdf" http://localhost:8080/v1/extract

# Also return the text per page / sheet.
curl -F "file=@sales.xlsx" "http://localhost:8080/v1/extract?includeSegments=true"

curl http://localhost:8080/v1/formats
curl http://localhost:8080/health/live
curl http://localhost:8080/health/ready
curl http://localhost:8080/openapi/v1.json
```

A successful response:

```json
{
  "status": "succeeded",
  "format": "pdf",
  "fileName": "contract.pdf",
  "sizeBytes": 482113,
  "sha256": "9f2c...e1",
  "text": "...",
  "charCount": 18234,
  "truncated": false,
  "metadata": {
    "title": "Master Services Agreement",
    "author": null,
    "createdUtc": "2026-03-02T14:11:09Z",
    "modifiedUtc": "2026-03-04T09:30:00Z",
    "pageCount": 12
  },
  "segments": [ { "kind": "page", "index": 1, "label": null, "text": "..." } ],
  "warnings": [],
  "durationMs": 412
}
```

`segments` is present only with `includeSegments=true`. A file that parses but yields no text is still a `200`, with `status` `empty` or `needs_ocr` and an empty `text`. `GET /v1/formats` returns `[{ "format": "pdf", "extensions": [".pdf"] }, { "format": "word", "extensions": [".docx", ".docm", ".dotx", ".dotm"] }, ...]`. `format` names the document family whose extractor read the file, not its extension: a `.docm` reports `word`, an `.xlsb` reports `excel`, and a PDF renamed to `.txt` reports `pdf` with a warning.

Errors are RFC 9457 problem details (`application/problem+json`) with a stable `code`. The body carries the code and a generic message only; exception details go to the logs.

| HTTP status | `code` | Cause |
| --- | --- | --- |
| 400 | `missing_file` | No `file` part, more than one part, an empty file, or a malformed multipart body |
| 413 | `file_too_large` | Upload exceeds `Extraction:MaxFileSizeBytes` |
| 415 | `unsupported_file_type` | No extractor accepts the content |
| 422 | `password_protected` | The file needs a password |
| 422 | `corrupt_file` | The file cannot be parsed |
| 422 | `limit_exceeded` | Uncompressed size, page or archive-entry limit exceeded |
| 422 | `extraction_timeout` | Extraction exceeded the timeout |
| 503 | `busy` | Concurrency queue is full; the response carries `Retry-After` |
| 500 | `internal_error` | Anything else |

### How a file is identified

Content decides first: PDF, Word, Excel, PowerPoint and OpenDocument files are recognized by signature whatever the file is called, so a PDF named `report.txt` is extracted as a PDF (with a warning). HTML, XML, CSV, email and plain text have no reliable signature, so they are chosen by file extension and then checked for plausibility. Send the real file name.

A password-protected Word, Excel, PowerPoint or OpenDocument file returns `password_protected`. Legacy Office files, encrypted modern Office files and several other formats share one container format (the compound file): a container holding an Excel workbook is read as `excel-legacy` whatever it is called, and any other container returns `unsupported_file_type` unless its extension is that of a modern Word, Excel or PowerPoint file (legacy `.doc` and `.ppt`, for example, are unsupported).

## Output guarantees

The service never touches a database, but its output is shaped for one. The consumer is expected to pass `text` as a parameterized `NVARCHAR(MAX)` value and index it with an English (LCID 1033) full-text index.

- `text` is valid Unicode with no null characters and no control characters other than tab and newline, so it can be written to an `NVARCHAR(MAX)` column as-is.
- `text` is never longer than `Extraction:MaxExtractedChars`; `truncated` says when it was cut. `charCount` is its length in UTF-16 code units, the unit `NVARCHAR` uses.
- `sha256` is the hash of the uploaded bytes, usable to detect duplicate or changed files.
- `format` is the extractor's stable id, safe to store as the file type.
- `status` separates real text (`succeeded`) from files worth routing elsewhere (`empty`, `needs_ocr`).
- With `includeSegments=true` the consumer can store per-page or per-sheet text to report where a search hit occurred.
- The same file always produces the same output for a given service version.

Every format goes through one normalizer: control characters removed, unpaired surrogates replaced, line endings unified to `\n`, Unicode form C, Latin ligatures expanded (`ﬁ` → `fi`), soft hyphens and zero-width characters removed, every space separator turned into a plain space, runs of spaces collapsed (tabs kept: they separate table and spreadsheet cells), trailing whitespace trimmed per line, and blank-line runs capped at one blank line. Segments are joined with a blank line; each sheet is preceded by a line with its name.

What each format returns:

| Format | Segments | Notes |
| --- | --- | --- |
| `pdf` | One per page | Reading order is best-effort. Text in images, annotations, form values and attachments are not extracted. |
| `word` | One | `.docx`, `.docm`, `.dotx` and `.dotm`. Body, then footnotes, endnotes, and each distinct header and footer. Tracked insertions are included, deletions and comments are not. Table cells are tab-separated. |
| `excel` | One per sheet, labelled with the sheet name | `.xlsx`, `.xlsm`, binary `.xlsb`, `.xltx` and `.xltm`. Cached values, never formula text. Dates as `yyyy-MM-dd` or `yyyy-MM-dd HH:mm:ss`; booleans as `TRUE`/`FALSE`; error cells skipped. Macros are never read. |
| `excel-legacy` | One per sheet, labelled with the sheet name | Same text as `excel`. Excel 97-2003 files and the older Excel 5/95 format. Title, author and dates are not read, so `metadata` is empty. |
| `powerpoint` | One per slide, labelled with the slide title | `.pptx`, `.pptm`, `.ppsx`, `.ppsm`, `.potx` and `.potm`. Slides in presentation order; `index` is the slide number. Text of shapes and tables (cells tab-separated), then the slide's speaker notes. Slide-number and date placeholders are left out. |
| `opendocument-text` | One | `.odt` and `.ott`. Body, then footnotes and endnotes, then each distinct page header and footer. Tracked deletions and comments are left out. Table cells are tab-separated. |
| `opendocument-spreadsheet` | One per sheet, labelled with the sheet name | `.ods` and `.ots`. Formatted like `excel`: stored values rather than their displayed form, error cells skipped, formulas never returned. |
| `opendocument-presentation` | One per slide, labelled with the slide title | `.odp` and `.otp`. Like `powerpoint`: shape and table text, then speaker notes; page-number and date placeholders are left out. |
| `html` | One | Visible text of `body`, entities decoded, image `alt` text included. No scripts, styles, hidden elements, URLs or tag names. Malformed markup is never an error. |
| `xml` | One | `.xml` and `.svg`. Text and CDATA nodes, one per line. In an SVG, scripts and style rules are left out. DTDs are skipped and nothing external is resolved. |
| `csv` | One | `.csv` and `.tsv`. One line per record, fields tab-separated. The separator (comma, semicolon, tab or pipe) and the encoding are detected. Values are returned as written. |
| `email` | One | `Subject`, `From`, `To`, `Cc` and `Bcc` lines, the body, then an `Attachments:` line naming the attached files. The plain-text body is used when there is one, otherwise the visible text of the HTML body. A forwarded message attached to the message is included the same way. `metadata` carries the subject as title, the sender as author and the sent date. |
| `text` | One | `.txt`, `.md`, `.markdown`, `.rst`, `.log`, `.json`, `.jsonl`, `.yaml`, `.yml`, `.toml`, `.ini`, `.cfg` and `.conf`. The decoded content; Markdown, JSON and other syntax is left in place. |

## Configuration

Settings bind from `appsettings.json`, then environment variables (`Extraction__MaxPages=1000`). Invalid values stop the service at startup with a message naming the setting.

| Setting | Default | Meaning |
| --- | --- | --- |
| `Extraction:MaxFileSizeBytes` | 104857600 (100 MB) | Largest accepted upload. Kestrel's request limit follows it. |
| `Extraction:TimeoutSeconds` | 120 | Per-file extraction timeout |
| `Extraction:MaxConcurrentExtractions` | Processor count | Parallel extractions |
| `Extraction:MaxQueuedExtractions` | 100 | Waiting requests before `503` |
| `Extraction:MaxExtractedChars` | 20000000 | Text length cap before truncation |
| `Extraction:MaxPages` | 5000 | PDF page limit; also the slide limit for PowerPoint |
| `Extraction:MaxUncompressedBytes` | 1073741824 (1 GB) | ZIP total uncompressed size |
| `Extraction:MaxArchiveEntries` | 10000 | ZIP entry count |
| `Extraction:MaxCompressionRatio` | 200 | ZIP per-entry compression ratio |
| `Extraction:TempDirectory` | System temp path | Where uploads are buffered |
| `Extraction:Pdf:MinCharsPerPage` | 10 | Below this average of non-whitespace characters per page, status is `needs_ocr` |
| `Extraction:Xlsx:IncludeHiddenSheets` | true | Extract hidden worksheets (applies to every Excel format and to `.ods`) |
| `Extraction:Pptx:IncludeSpeakerNotes` | true | Add each slide's speaker notes after its text (PowerPoint and `.odp`) |
| `Extraction:Pptx:IncludeHiddenSlides` | true | Extract slides marked as hidden (PowerPoint and `.odp`) |
| `Extraction:Xml:IncludeAttributeValues` | false | Return XML attribute values as text |

**Logging.** One structured line per extraction on completion: format, outcome (status or error code), size, character count, segment count, duration, SHA-256, correlation id and file name. Extracted text and file contents are never logged.

**Metrics.** Published through `System.Diagnostics.Metrics` under the meter `TextExtraction`: `textextraction.extractions` (counter; tags `format`, `outcome`), `textextraction.duration` (histogram, ms; tag `format`), `textextraction.file_size` (histogram, bytes) and `textextraction.in_progress` (gauge). Watch them locally with `dotnet-counters monitor --counters TextExtraction`.

## Adding a file type

One class and one registration line. Nothing in the pipeline or the API changes: detection, limits, timeout, normalization, the API responses, `GET /v1/formats`, logging and metrics all pick the format up from the registry.

1. Create a class implementing `ITextExtractor`, in `TextExtraction.Extractors` or in a new project if the format brings a heavy dependency.
2. Choose a unique lowercase `FormatId` named for the document family rather than an extension (words joined by hyphens, e.g. `excel-legacy`), list the `FileExtensions`, and implement `CanHandleAsync` from the format's signature. It must be cheap, must not throw on foreign content, and must leave the stream position unchanged. Set `Detection` to `Extension` only for a text format that has no signature.
3. Implement `ExtractAsync` to return raw segments, metadata and warnings. Do not normalize text. Check the cancellation token as you go, stop once the collected text passes `options.MaxExtractedChars`, and rethrow library exceptions as `CorruptFileException`, `PasswordProtectedException` or `LimitExceededException` with the original as `InnerException`.
4. Register it:

   ```csharp
   services.AddTextExtractor<PptxTextExtractor>();
   ```

5. Add fixture files and a test class that inherits `ExtractorConformanceTests`, supplying the extractor and its fixtures.

A format with a new kind of unit (slides, say) also adds a value to `SegmentKind`. `tests/TextExtraction.Tests/TestExtractors.cs` has a complete throwaway example (`NoteTextExtractor`), which the test suite serves through `/v1/extract` without touching `src/`.

## Using the library directly

```csharp
var services = new ServiceCollection();
services.AddTextExtraction(configuration);   // binds the "Extraction" section
services.AddDefaultExtractors();             // the built-in formats

await using var provider = services.BuildServiceProvider();
var extraction = provider.GetRequiredService<ITextExtractionService>();

await using var file = File.OpenRead("contract.pdf");
ExtractionResult result = await extraction.ExtractAsync(file, "contract.pdf", cancellationToken);
```

Failures are exceptions deriving from `TextExtractionException`, each with a stable `Code`.

## Known limitations

- **Scanned documents are flagged, not read.** A PDF with no text layer returns `needs_ocr`; there is no OCR.
- **PDF reading order is best-effort** for multi-column and heavily formatted layouts.
- **A parser stuck inside one page can outlive its timeout.** The parsing libraries are synchronous, so the request fails with `extraction_timeout` on time, but the worker thread is abandoned until the parser returns. It keeps its concurrency slot until then, so stuck parsers cannot pile up beyond `MaxConcurrentExtractions`.
- **HTML, XML, CSV, email and plain text are identified by file extension**, so they need a correct file name.
- **Not supported in v1:** legacy `.doc` and `.ppt`, Outlook `.msg` and mailbox files, and password entry for protected files.
- Words hyphenated across line ends are not rejoined.
- Excel cell comments, charts, shapes and headers/footers are not extracted.
- **PowerPoint:** text inside SmartArt diagrams, charts and embedded objects, picture alt text, comments, and slide master or layout text are not extracted. A presentation with more than `MaxPages` slides returns `limit_exceeded`.
- **OpenDocument:** text in charts, formula objects and embedded documents, picture descriptions, and spreadsheet page headers and footers are not extracted. A time-of-day cell in a spreadsheet is returned as a duration (`14:30:00`). The single-file "flat XML" variants (`.fodt`, `.fods`, `.fodp`) are not recognized. As everywhere, runs of spaces and indentation are collapsed by normalization.
- **Email:** attachments are named but not opened, so their text is not searchable through the message. An encrypted (S/MIME or PGP) body is not read; the headers are still returned, with a warning. A message is never `corrupt_file`: the parser reads whatever it can from a damaged one.
- **CSV:** a quoted field may contain line breaks or tabs; they are returned as they are, so such a record spans more than one line of the text.
- **Legacy `.xls` files:** document properties are not read, and damage is detected less reliably than in the other formats. A file whose workbook cannot be followed at all returns `corrupt_file`, but one damaged inside a single sheet may return the text that could still be read, without a warning. A workbook saved outside a compound file (Excel 4 and earlier) is not recognized.

See [DECISIONS.md](DECISIONS.md) for the choices made where the specification was silent.

## License

[MIT](LICENSE)
