using System.Text.Json;

namespace GameTranslator.Infrastructure.Ocr;

internal static class PortableComponentCatalog
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T Read<T>(string file)
    {
        using var stream = typeof(PortableComponentCatalog).Assembly
            .GetManifestResourceStream($"GameTranslator.Infrastructure.Ocr.{file}");
        return JsonSerializer.Deserialize<T>(stream ?? throw new InvalidDataException($"Missing {file}."), Options)
            ?? throw new InvalidDataException($"Invalid {file}.");
    }

    internal sealed record GpuCatalog(PortableArtifact Python, PortableArtifact[] Wheels, PortableArtifact[] Model);
}
