using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TextExtraction.Api;

/// <summary>The parts of the OpenAPI document that cannot be inferred from the endpoint signatures.</summary>
internal static class OpenApiDescription
{
    public const string DocumentName = "v1";

    public static void Configure(OpenApiOptions options)
    {
        options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;

        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = "Text Extraction Service",
                Version = DocumentName,
                Description = "Stateless service that accepts a file (PDF, Word, Excel, HTML, XML, plain text) and returns its full text, normalized for storage in a SQL Server full-text indexed column.",
            };
            return Task.CompletedTask;
        });

        // Enums are serialized as snake_case strings; say so explicitly.
        options.AddSchemaTransformer((schema, _, _) =>
        {
            if (schema.Enum is { Count: > 0 } && schema.Type is null)
            {
                schema.Type = JsonSchemaType.String;
            }

            return Task.CompletedTask;
        });

        // The extract endpoint reads the multipart body as a stream, so its shape is declared here.
        options.AddOperationTransformer((operation, _, _) =>
        {
            if (operation.OperationId == Endpoints.ExtractOperationId)
            {
                operation.RequestBody = new OpenApiRequestBody
                {
                    Required = true,
                    Description = "The file to extract, as the single part of a multipart/form-data body.",
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["multipart/form-data"] = new()
                        {
                            Schema = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { "file" },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    ["file"] = new OpenApiSchema
                                    {
                                        Type = JsonSchemaType.String,
                                        Format = "binary",
                                        Description = "The file content. Send the real file name: HTML, XML and plain text are identified by extension.",
                                    },
                                },
                            },
                        },
                    },
                };
            }

            return Task.CompletedTask;
        });
    }
}
