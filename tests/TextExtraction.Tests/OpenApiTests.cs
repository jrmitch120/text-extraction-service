using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TextExtraction.Core;
using TextExtraction.Tests.Fixtures;

namespace TextExtraction.Tests;

public sealed class OpenApiTests : IDisposable
{
    private const string ProblemJson = "application/problem+json";

    // ApiHost runs in the Production environment.
    private readonly ApiHost _api = new();

    public void Dispose() => _api.Dispose();

    private async Task<JsonElement> DocumentAsync(ApiHost? api = null)
    {
        using var response = await (api ?? _api).CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    private static JsonElement Resolve(JsonElement document, JsonElement schema)
    {
        while (schema.TryGetProperty("$ref", out var reference))
        {
            var path = reference.GetString()!;
            Assert.StartsWith("#/", path);
            schema = path[2..].Split('/').Aggregate(document, (node, segment) => node.GetProperty(segment));
        }

        return schema;
    }

    [Fact]
    public async Task Document_is_served_in_production_as_openapi_3_1_with_title_and_version()
    {
        var document = await DocumentAsync();

        Assert.StartsWith("3.1", document.GetProperty("openapi").GetString());
        Assert.Equal("Text Extraction Service", document.GetProperty("info").GetProperty("title").GetString());
        Assert.Equal("v1", document.GetProperty("info").GetProperty("version").GetString());
        Assert.False(string.IsNullOrWhiteSpace(document.GetProperty("info").GetProperty("description").GetString()));
    }

    [Fact]
    public async Task Every_endpoint_has_a_unique_operation_id_a_summary_and_a_tag()
    {
        var document = await DocumentAsync();
        var operations = document.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(op => (Route: $"{op.Name.ToUpperInvariant()} {path.Name}", Operation: op.Value)))
            .ToArray();

        Assert.Equal(
            ["GET /health/live", "GET /health/ready", "GET /v1/formats", "POST /v1/extract"],
            operations.Select(o => o.Route).Order());
        Assert.All(operations, o =>
        {
            Assert.False(string.IsNullOrWhiteSpace(o.Operation.GetProperty("operationId").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(o.Operation.GetProperty("summary").GetString()));
            Assert.NotEmpty(o.Operation.GetProperty("tags").EnumerateArray());
        });
        Assert.Equal(4, operations.Select(o => o.Operation.GetProperty("operationId").GetString()).Distinct().Count());
    }

    [Fact]
    public async Task Extract_declares_the_multipart_file_part_and_the_include_segments_parameter()
    {
        var document = await DocumentAsync();
        var extract = document.GetProperty("paths").GetProperty("/v1/extract").GetProperty("post");

        var body = extract.GetProperty("requestBody");
        Assert.True(body.GetProperty("required").GetBoolean());
        var form = Resolve(document, body.GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema"));
        Assert.Equal("object", form.GetProperty("type").GetString());
        Assert.Equal(["file"], form.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        var file = Resolve(document, form.GetProperty("properties").GetProperty("file"));
        Assert.Equal("string", file.GetProperty("type").GetString());
        Assert.Equal("binary", file.GetProperty("format").GetString());

        var parameter = Assert.Single(extract.GetProperty("parameters").EnumerateArray());
        Assert.Equal("includeSegments", parameter.GetProperty("name").GetString());
        Assert.Equal("query", parameter.GetProperty("in").GetString());
        Assert.False(parameter.TryGetProperty("required", out var required) && required.GetBoolean());
        Assert.Equal("boolean", parameter.GetProperty("schema").GetProperty("type").GetString());
        Assert.False(parameter.GetProperty("schema").GetProperty("default").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(parameter.GetProperty("description").GetString()));
    }

    [Fact]
    public async Task Success_and_error_responses_are_documented_with_named_schemas()
    {
        var document = await DocumentAsync();
        var paths = document.GetProperty("paths");

        var extract = paths.GetProperty("/v1/extract").GetProperty("post").GetProperty("responses");
        Assert.Equal("#/components/schemas/ExtractResponse",
            extract.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "413", "415", "422", "500", "503" })
        {
            Assert.Equal("#/components/schemas/ProblemResponse",
                extract.GetProperty(status).GetProperty("content").GetProperty(ProblemJson).GetProperty("schema").GetProperty("$ref").GetString());
        }

        var formats = paths.GetProperty("/v1/formats").GetProperty("get").GetProperty("responses");
        var list = formats.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema");
        Assert.Equal("array", list.GetProperty("type").GetString());
        Assert.Equal("#/components/schemas/FormatResponse", list.GetProperty("items").GetProperty("$ref").GetString());
        Assert.True(formats.GetProperty("500").GetProperty("content").TryGetProperty(ProblemJson, out _));

        var ready = paths.GetProperty("/health/ready").GetProperty("get").GetProperty("responses");
        Assert.True(ready.TryGetProperty("200", out _));
        Assert.True(ready.TryGetProperty("503", out _));

        var schemas = document.GetProperty("components").GetProperty("schemas");
        foreach (var name in new[] { "ExtractResponse", "SegmentResponse", "MetadataResponse", "FormatResponse", "ProblemResponse" })
        {
            Assert.True(schemas.TryGetProperty(name, out _), $"Schema {name} is missing.");
        }
    }

    [Fact]
    public async Task Schemas_mark_required_and_nullable_properties_list_enums_and_describe_every_property()
    {
        var document = await DocumentAsync();
        var schemas = document.GetProperty("components").GetProperty("schemas");

        string[] Enum(string name) => [.. schemas.GetProperty(name).GetProperty("enum").EnumerateArray().Select(v => v.GetString()!)];
        Assert.Equal(["succeeded", "empty", "needs_ocr"], Enum("ExtractionStatus"));
        Assert.Equal(["document", "page", "sheet", "slide"], Enum("SegmentKind"));
        Assert.Equal(
            ["missing_file", "file_too_large", "unsupported_file_type", "password_protected", "corrupt_file", "limit_exceeded", "extraction_timeout", "busy", "internal_error"],
            Enum("ErrorCode"));
        Assert.Equal("string", schemas.GetProperty("ErrorCode").GetProperty("type").GetString());

        string[] Required(string name) => [.. schemas.GetProperty(name).GetProperty("required").EnumerateArray().Select(v => v.GetString()!)];
        Assert.Equal(
            ["status", "format", "fileName", "sizeBytes", "sha256", "text", "charCount", "truncated", "metadata", "warnings", "durationMs"],
            Required("ExtractResponse"));
        Assert.Equal(["kind", "index", "label", "text"], Required("SegmentResponse"));
        Assert.Equal(["type", "title", "status", "detail", "code"], Required("ProblemResponse"));

        string TypeOf(string schema, string property)
        {
            var type = schemas.GetProperty(schema).GetProperty("properties").GetProperty(property).GetProperty("type");
            return type.ValueKind == JsonValueKind.Array ? string.Join("|", type.EnumerateArray().Select(t => t.GetString()).Order()) : type.GetString()!;
        }

        Assert.Equal("string", TypeOf("ExtractResponse", "text"));
        Assert.Equal("integer", TypeOf("ExtractResponse", "sizeBytes"));
        Assert.Equal("null|string", TypeOf("ExtractResponse", "fileName"));
        Assert.Equal("null|string", TypeOf("SegmentResponse", "label"));
        Assert.Equal("null|string", TypeOf("MetadataResponse", "createdUtc"));
        Assert.Equal("integer|null", TypeOf("MetadataResponse", "pageCount"));
        Assert.Equal("array|null", TypeOf("ExtractResponse", "segments"));
        Assert.Equal("date-time", schemas.GetProperty("MetadataResponse").GetProperty("properties").GetProperty("createdUtc").GetProperty("format").GetString());

        foreach (var schema in schemas.EnumerateObject().Where(s => s.Value.TryGetProperty("properties", out _)))
        {
            foreach (var property in schema.Value.GetProperty("properties").EnumerateObject())
            {
                Assert.True(
                    property.Value.TryGetProperty("description", out var description) && !string.IsNullOrWhiteSpace(description.GetString()),
                    $"{schema.Name}.{property.Name} has no description.");
            }
        }
    }

    [Fact]
    public async Task Document_offers_no_documentation_ui()
    {
        var client = _api.CreateClient();
        foreach (var path in new[] { "/swagger", "/swagger/index.html", "/scalar", "/redoc", "/docs" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        }
    }

    // ---------- Real responses against the documented schemas ----------

    /// <summary>A small JSON Schema check covering the keywords the document uses.</summary>
    private static void AssertMatches(JsonElement document, JsonElement schema, JsonElement value, string path)
    {
        schema = Resolve(document, schema);

        if (schema.TryGetProperty("type", out var type))
        {
            var allowed = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
            var actual = value.ValueKind switch
            {
                JsonValueKind.Null => "null",
                JsonValueKind.String => "string",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                JsonValueKind.Array => "array",
                JsonValueKind.Object => "object",
                JsonValueKind.Number => value.TryGetInt64(out _) ? "integer" : "number",
                _ => "undefined",
            };
            Assert.True(allowed.Contains(actual) || (actual == "integer" && allowed.Contains("number")),
                $"{path}: {actual} is not one of [{string.Join(", ", allowed)}].");
        }

        if (schema.TryGetProperty("enum", out var values) && value.ValueKind != JsonValueKind.Null)
        {
            Assert.Contains(value.GetString(), values.EnumerateArray().Select(v => v.GetString()));
        }

        if (schema.TryGetProperty("format", out var format) && format.GetString() == "date-time" && value.ValueKind == JsonValueKind.String)
        {
            Assert.EndsWith("Z", value.GetString());
            Assert.True(value.TryGetDateTimeOffset(out _), $"{path}: not an ISO 8601 timestamp.");
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
            {
                foreach (var name in required.EnumerateArray())
                {
                    Assert.True(value.TryGetProperty(name.GetString()!, out _), $"{path}: required property '{name}' is missing.");
                }
            }

            var properties = schema.GetProperty("properties");
            foreach (var property in value.EnumerateObject())
            {
                Assert.True(properties.TryGetProperty(property.Name, out var propertySchema), $"{path}: property '{property.Name}' is not documented.");
                AssertMatches(document, propertySchema, property.Value, $"{path}.{property.Name}");
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                AssertMatches(document, schema.GetProperty("items"), item, $"{path}[{index++}]");
            }
        }
    }

    private static async Task AssertDocumentedAsync(JsonElement document, string method, string route, HttpResponseMessage response)
    {
        var status = ((int)response.StatusCode).ToString();
        var responses = document.GetProperty("paths").GetProperty(route).GetProperty(method).GetProperty("responses");
        Assert.True(responses.TryGetProperty(status, out var documented), $"{method} {route} does not document status {status}.");
        var mediaType = response.Content.Headers.ContentType!.MediaType!;
        Assert.True(documented.GetProperty("content").TryGetProperty(mediaType, out var content), $"{method} {route} {status} does not document {mediaType}.");
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        AssertMatches(document, content.GetProperty("schema"), body, $"{method} {route} {status}");
    }

    [Fact]
    public async Task Real_responses_match_the_documented_schemas()
    {
        var control = new SlowExtractorControl();
        using var api = new ApiHost(
            new() { ["Extraction:MaxConcurrentExtractions"] = "1", ["Extraction:MaxQueuedExtractions"] = "0", ["Extraction:MaxFileSizeBytes"] = "200000" },
            s => s.AddSingleton(control).AddTextExtractor<SlowTextExtractor>().AddTextExtractor<ThrowingTextExtractor>());
        var document = await DocumentAsync(api);
        var client = api.CreateClient();

        Task<HttpResponseMessage> Extract(byte[] content, string? fileName, string query = "") =>
            client.PostAsync("/v1/extract" + query, ApiHost.Upload(content, fileName));

        // Success, with and without segments, for paged, sheet and single-body formats.
        await AssertDocumentedAsync(document, "post", "/v1/extract", await Extract(Samples.PdfNormal, "contract.pdf", "?includeSegments=true"));
        await AssertDocumentedAsync(document, "post", "/v1/extract", await Extract(Samples.XlsxNormal, "sales.xlsx", "?includeSegments=true"));
        await AssertDocumentedAsync(document, "post", "/v1/extract", await Extract(Samples.DocxNormal, "report.docx"));
        await AssertDocumentedAsync(document, "post", "/v1/extract", await Extract(Samples.PdfImageOnly, "scan.pdf", "?includeSegments=true"));
        await AssertDocumentedAsync(document, "post", "/v1/extract", await Extract(Samples.PdfNormal, null));

        // One real response per documented error status.
        var errors = new (HttpStatusCode Status, Func<Task<HttpResponseMessage>> Send)[]
        {
            (HttpStatusCode.BadRequest, () => client.PostAsync("/v1/extract", null)),
            (HttpStatusCode.RequestEntityTooLarge, () => Extract(new byte[200_001], "big.txt")),
            (HttpStatusCode.UnsupportedMediaType, () => Extract(Samples.RandomBytes, "binary.txt")),
            (HttpStatusCode.UnprocessableEntity, () => Extract(Samples.PdfPasswordProtected, "locked.pdf")),
            (HttpStatusCode.UnprocessableEntity, () => Extract(Samples.XmlMalformed, "broken.xml")),
            (HttpStatusCode.UnprocessableEntity, () => Extract(Samples.ZipBomb, "bomb.docx")),
            (HttpStatusCode.InternalServerError, () => Extract(ThrowingTextExtractor.SampleFile, "x.boom")),
        };
        foreach (var (status, send) in errors)
        {
            using var response = await send();
            Assert.Equal(status, response.StatusCode);
            await AssertDocumentedAsync(document, "post", "/v1/extract", response);
        }

        var running = Extract(SlowTextExtractor.SampleFile, "x.slow");
        await control.Started;
        using (var busy = await Extract(Samples.TextUtf8, "notes.txt"))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
            await AssertDocumentedAsync(document, "post", "/v1/extract", busy);
        }

        control.Release.Set();
        await AssertDocumentedAsync(document, "post", "/v1/extract", await running);

        await AssertDocumentedAsync(document, "get", "/v1/formats", await client.GetAsync("/v1/formats"));
        await AssertDocumentedAsync(document, "get", "/health/live", await client.GetAsync("/health/live"));
        await AssertDocumentedAsync(document, "get", "/health/ready", await client.GetAsync("/health/ready"));
    }
}
