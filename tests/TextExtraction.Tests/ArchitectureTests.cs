using System.Reflection;
using System.Xml.Linq;
using TextExtraction.Core;
using TextExtraction.Extractors;

namespace TextExtraction.Tests;

/// <summary>Guards the constraints the build cannot express: lean dependencies and one-way references.</summary>
public sealed class ArchitectureTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TextExtraction.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("TextExtraction.sln was not found above the test output directory.");
    }

    private static string[] Packages(string projectFile) =>
        [.. XDocument.Load(Path.Combine(Root, projectFile)).Descendants("PackageReference").Select(p => p.Attribute("Include")!.Value)];

    private static string[] ProjectReferences(string projectFile) =>
        [.. XDocument.Load(Path.Combine(Root, projectFile)).Descendants("ProjectReference").Select(p => Path.GetFileNameWithoutExtension(p.Attribute("Include")!.Value.Replace('\\', '/')))];

    [Fact]
    public void Solution_references_no_database_orm_caching_or_restrictively_licensed_package()
    {
        string[] forbidden =
        [
            "EntityFramework", "Dapper", "SqlClient", "Npgsql", "MySql", "Sqlite", "Oracle", "Mongo", "Cosmos", "NHibernate", "LinqToDB",
            "Redis", "Caching", "Memcached", "Hangfire", "Quartz",
            "iText", "EPPlus", "Aspose", "Syncfusion", "IronPdf", "Swashbuckle", "NSwag", "Scalar",
        ];
        var central = XDocument.Load(Path.Combine(Root, "Directory.Packages.props")).Descendants("PackageVersion").ToArray();
        var referenced = Directory.GetFiles(Root, "*.csproj", SearchOption.AllDirectories)
            .SelectMany(f => XDocument.Load(f).Descendants("PackageReference").Select(p => p.Attribute("Include")!.Value));

        Assert.All(central.Select(p => p.Attribute("Include")!.Value).Concat(referenced), package =>
            Assert.DoesNotContain(forbidden, f => package.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Every_package_version_is_pinned_exactly_and_centrally()
    {
        var central = XDocument.Load(Path.Combine(Root, "Directory.Packages.props")).Descendants("PackageVersion").ToArray();
        Assert.NotEmpty(central);
        Assert.All(central, p => Assert.Matches(@"^\[\d+(\.\d+){1,3}\]$", p.Attribute("Version")!.Value));

        foreach (var project in Directory.GetFiles(Root, "*.csproj", SearchOption.AllDirectories))
        {
            Assert.All(XDocument.Load(project).Descendants("PackageReference"), p => Assert.Null(p.Attribute("Version")));
        }
    }

    [Fact]
    public void Dependencies_point_one_way_api_to_extractors_to_core()
    {
        Assert.Empty(ProjectReferences("src/TextExtraction.Core/TextExtraction.Core.csproj"));
        Assert.Equal(["TextExtraction.Core"], ProjectReferences("src/TextExtraction.Extractors/TextExtraction.Extractors.csproj"));
        Assert.Equal(["TextExtraction.Extractors"], ProjectReferences("src/TextExtraction.Api/TextExtraction.Api.csproj"));
    }

    [Fact]
    public void Core_references_no_parsing_library()
    {
        Assert.All(Packages("src/TextExtraction.Core/TextExtraction.Core.csproj"), p => Assert.StartsWith("Microsoft.Extensions.", p));
        Assert.All(
            typeof(ITextExtractor).Assembly.GetReferencedAssemblies().Select(a => a.Name!),
            name => Assert.True(name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal), name));
        Assert.Equal(
            ["AngleSharp", "DocumentFormat.OpenXml", "ExcelDataReader", "MimeKit.Core", "PdfPig"],
            Packages("src/TextExtraction.Extractors/TextExtraction.Extractors.csproj").Order());
    }

    [Fact]
    public void Extractors_know_nothing_about_http()
    {
        Assert.DoesNotContain(
            typeof(PdfTextExtractor).Assembly.GetReferencedAssemblies(),
            a => a.Name!.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_treats_warnings_as_errors_with_nullable_enabled()
    {
        var props = XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        Assert.Equal("true", props.Descendants("TreatWarningsAsErrors").Single().Value);
        Assert.Equal("enable", props.Descendants("Nullable").Single().Value);
        Assert.Equal("net10.0", props.Descendants("TargetFramework").Single().Value);
        Assert.DoesNotContain(
            Directory.GetFiles(Root, "*.csproj", SearchOption.AllDirectories).Append(Path.Combine(Root, "Directory.Build.props")),
            f => File.ReadAllText(f).Contains("NoWarn", StringComparison.OrdinalIgnoreCase));
    }
}
