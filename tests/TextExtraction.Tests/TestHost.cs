using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TextExtraction.Core;
using TextExtraction.Extractors;

namespace TextExtraction.Tests;

/// <summary>A private temp directory, so a test can assert that nothing is left behind.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("textextract-tests-").FullName;

    public string[] Files => Directory.GetFiles(Path);

    /// <summary>Waits briefly for the directory to empty: cleanup after an aborted request is asynchronous.</summary>
    public async Task<string[]> FilesAfterSettlingAsync()
    {
        for (var i = 0; i < 100 && Files.Length > 0; i++)
        {
            await Task.Delay(50);
        }

        return Files;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>The pipeline hosted in-process, without the API: what a consuming library would do.</summary>
internal sealed class InProcessPipeline : IDisposable
{
    private readonly ServiceProvider _provider;

    public InProcessPipeline(Dictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        var values = new Dictionary<string, string?>(settings ?? []) { ["Extraction:TempDirectory"] = Temp.Path };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddTextExtraction(configuration);
        services.AddDefaultExtractors();
        configure?.Invoke(services);
        _provider = services.BuildServiceProvider();
    }

    public TempDirectory Temp { get; } = new();

    public ITextExtractionService Service => _provider.GetRequiredService<ITextExtractionService>();

    public T Get<T>()
        where T : notnull => _provider.GetRequiredService<T>();

    public Task<ExtractionResult> ExtractAsync(byte[] content, string? fileName, CancellationToken ct = default) =>
        Service.ExtractAsync(new MemoryStream(content), fileName, ct);

    public void Dispose()
    {
        _provider.Dispose();
        Temp.Dispose();
    }
}

/// <summary>The real API, hosted in memory in the Production environment.</summary>
internal sealed class ApiHost : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Dictionary<string, string?> _settings;
    private readonly Action<IServiceCollection>? _configure;

    public ApiHost(Dictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        _settings = settings ?? [];
        _configure = configure;
    }

    public TempDirectory Temp { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("Extraction:TempDirectory", Temp.Path);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (_configure is not null)
        {
            builder.ConfigureServices(_configure);
        }
    }

    public static MultipartFormDataContent Upload(byte[] content, string? fileName, string partName = "file")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (fileName is null)
        {
            form.Add(file, partName);
        }
        else
        {
            form.Add(file, partName, fileName);
        }

        return form;
    }

    public async Task<(HttpResponseMessage Response, JsonElement Body)> ExtractAsync(
        byte[] content, string? fileName, bool includeSegments = false, CancellationToken ct = default)
    {
        using var form = Upload(content, fileName);
        var response = await CreateClient().PostAsync($"/v1/extract?includeSegments={(includeSegments ? "true" : "false")}", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        return (response, JsonDocument.Parse(body).RootElement);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Temp.Dispose();
    }
}
