using System;
using System.IO;
using Android.Content;
using Android.Content.Res;

namespace ScriptPrompter.Droid;

/// <summary>
/// sherpa-onnx reads models from file paths, so the bundled assets are copied once into the
/// app's private storage. Nothing is downloaded: everything comes from inside the APK.
/// </summary>
internal static class AssetInstaller
{
    private const string Version = "1";

    public static string Install(Context context, Action<string> progress)
    {
        var root = Path.Combine(context.FilesDir!.AbsolutePath, "bundle-v" + Version);
        var marker = Path.Combine(root, ".complete");
        if (File.Exists(marker)) return root;

        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(root);
        var assets = context.Assets!;
        foreach (var top in new[] { "models", "fixtures", "thresholds.json", "sample-script.txt" })
        {
            Copy(assets, top, root, progress);
        }
        File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
        return root;
    }

    private static void Copy(AssetManager assets, string path, string root, Action<string> progress)
    {
        var children = assets.List(path) ?? [];
        if (children.Length == 0)
        {
            var target = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            progress($"Unpacking {path}");
            using var input = assets.Open(path);
            using var output = File.Create(target);
            input.CopyTo(output, 1 << 20);
            return;
        }
        foreach (var child in children) Copy(assets, path + "/" + child, root, progress);
    }
}
