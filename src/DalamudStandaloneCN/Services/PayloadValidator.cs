using DalamudStandaloneCN.Configuration;
using DalamudStandaloneCN.Infrastructure;

namespace DalamudStandaloneCN.Services;

internal sealed class PayloadValidator(StandalonePaths paths)
{
    public PayloadValidationResult Validate(StandaloneConfiguration configuration)
    {
        var layout = paths.ResolvePayloadLayout(configuration);
        var errors = new List<string>();

        RequireDirectory(layout.PayloadDirectory, "Payload 目录", errors);
        RequireFile(layout.InjectorPath, "Dalamud.Injector.exe", errors);
        RequireFile(layout.BootPath, "Dalamud.Boot.dll", errors);
        RequireFile(layout.DalamudPath, "Dalamud.dll", errors);
        RequireDirectory(layout.AssetDirectory, "Assets 目录", errors);
        RequireFile(Path.Combine(layout.AssetDirectory, "UIRes", "bannedplugin.json"), "Assets bannedplugin.json", errors);
        RequireDirectory(layout.RuntimeDirectory, "Runtime 目录", errors);

        return new PayloadValidationResult(layout, errors);
    }

    private static void RequireDirectory(string path, string description, ICollection<string> errors)
    {
        if (!Directory.Exists(path))
            errors.Add($"缺少{description}：{path}");
    }

    private static void RequireFile(string path, string description, ICollection<string> errors)
    {
        if (!File.Exists(path))
            errors.Add($"缺少 {description}：{path}");
    }
}

internal sealed record PayloadValidationResult(PayloadLayout Layout, IReadOnlyList<string> Errors)
{
    public bool IsValid => this.Errors.Count == 0;
}

