using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using TextExtraction.Api;
using TextExtraction.Core;
using TextExtraction.Extractors;

// Room for the multipart boundary and part headers on top of the file itself.
const long multipartOverheadBytes = 64 * 1024;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTextExtraction(builder.Configuration);
builder.Services.AddDefaultExtractors();

builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));

    // Numbers are numbers: keeps the published schema to plain integer types.
    json.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// Kestrel and form limits follow Extraction:MaxFileSizeBytes.
builder.Services.AddOptions<KestrelServerOptions>().Configure<IOptions<TextExtractionOptions>>((kestrel, extraction) =>
    kestrel.Limits.MaxRequestBodySize = extraction.Value.MaxFileSizeBytes + multipartOverheadBytes);
builder.Services.AddOptions<FormOptions>().Configure<IOptions<TextExtractionOptions>>((form, extraction) =>
    form.MultipartBodyLengthLimit = extraction.Value.MaxFileSizeBytes);

builder.Services.AddOpenApi(OpenApiDescription.DocumentName, OpenApiDescription.Configure);

var app = builder.Build();

// Build the pipeline now, so a bad extractor registration stops the service at startup.
app.Services.GetRequiredService<ITextExtractionService>();

// Anything unexpected becomes a generic 500; the exception itself only reaches the logs.
app.UseExceptionHandler(errorApp => errorApp.Run(context => Problems.Create(ErrorCode.InternalError).ExecuteAsync(context)));

app.MapOpenApi();
app.MapTextExtractionEndpoints();

app.Run();

/// <summary>Entry point, public so the tests can host the API in memory.</summary>
public partial class Program;
