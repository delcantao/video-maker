using Microsoft.Extensions.Options;

namespace VideoMaker.Infrastructure;

public sealed class LocalFileStorage(IOptions<AssetStorageOptions> options)
{
    public string RootPath { get; } = EnsureRoot(options.Value.RootPath);

    public string GetSceneFile(Guid projectId, Guid sceneId, string fileName) =>
        NormalizeRelative(
            Path.Combine(
                "projects",
                projectId.ToString("N"),
                "scenes",
                sceneId.ToString("N"),
                fileName));

    public string GetProjectFile(Guid projectId, string folder, string fileName) =>
        NormalizeRelative(
            Path.Combine("projects", projectId.ToString("N"), folder, fileName));

    public string GetAbsolutePath(string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException("O caminho do asset deve ser relativo.");
        }

        var absolutePath = Path.GetFullPath(Path.Combine(RootPath, relativePath));
        var rootPrefix = RootPath.EndsWith(Path.DirectorySeparatorChar)
            ? RootPath
            : RootPath + Path.DirectorySeparatorChar;
        if (!absolutePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("O caminho do asset está fora do armazenamento permitido.");
        }

        return absolutePath;
    }

    public string PrepareFile(string relativePath)
    {
        var absolutePath = GetAbsolutePath(relativePath);
        Directory.CreateDirectory(
            Path.GetDirectoryName(absolutePath)
            ?? throw new InvalidOperationException("Diretório de asset inválido."));
        return absolutePath;
    }

    public void Delete(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return;
        }

        var absolutePath = GetAbsolutePath(relativePath);
        if (File.Exists(absolutePath))
        {
            File.Delete(absolutePath);
        }
    }

    public void DeleteProject(Guid projectId)
    {
        var relativePath = NormalizeRelative(
            Path.Combine("projects", projectId.ToString("N")));
        var absolutePath = GetAbsolutePath(relativePath);
        if (Directory.Exists(absolutePath))
        {
            Directory.Delete(absolutePath, recursive: true);
        }
    }

    private static string NormalizeRelative(string path) =>
        path.Replace(Path.DirectorySeparatorChar, '/');

    private static string EnsureRoot(string configuredPath)
    {
        var root = Path.GetFullPath(configuredPath);
        Directory.CreateDirectory(root);
        return root;
    }
}
