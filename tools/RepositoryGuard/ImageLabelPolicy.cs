using System.Text.Json;
using System.Text.RegularExpressions;

namespace RepositoryGuard;

// A Dockerfile stage whose image would not say who uses it or what for: file, line of its FROM, missing label.
public sealed record UnlabelledStage(string Path, int Line, string MissingLabel);

// Use case: before a person or an AI deletes a local Docker image, the image itself names the project and script that use
// it and why, so that "no container runs it" is never mistaken for "unused". Every stage that can become an image, that
// is every stage not named build, carries both labels. A stage built on another stage restates them, because the
// purpose it would inherit is the other image's.
public static class ImageLabelPolicy
{
    public const string UsedByLabel = "k-lani.used-by";
    public const string PurposeLabel = "k-lani.purpose";

    private static readonly string[] RequiredLabels = [UsedByLabel, PurposeLabel];
    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules"];
    private static readonly Regex StageStart = new(@"^FROM\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BuildStage = new(@"\sAS\s+build$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex LabelStart = new(@"^LABEL\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The stage being read: where its FROM is, whether it only builds, and which required labels it has set.
    private sealed class Stage(int line, bool buildOnly)
    {
        public int Line { get; } = line;
        public bool BuildOnly { get; } = buildOnly;
        public HashSet<string> Labels { get; } = new(StringComparer.Ordinal);
    }

    public static IReadOnlyList<UnlabelledStage> Inspect(string path, string text)
    {
        var findings = new List<UnlabelledStage>();
        string[] lines = text.Split('\n');
        Stage? stage = null;
        bool insideLabel = false;

        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (StageStart.IsMatch(line))
            {
                AddMissing(path, stage, findings);
                stage = new Stage(index + 1, BuildStage.IsMatch(line));
            }
            insideLabel = LabelStart.IsMatch(line) || (insideLabel && line.Length > 0);
            if (insideLabel && stage != null)
                AddSetLabels(line, stage);
            insideLabel = insideLabel && line.EndsWith('\\');
        }
        AddMissing(path, stage, findings);

        return findings;
    }

    private static void AddSetLabels(string line, Stage stage)
    {
        foreach (string label in RequiredLabels)
        {
            if (line.Contains(label + "=", StringComparison.Ordinal))
                stage.Labels.Add(label);
        }
    }

    private static void AddMissing(string path, Stage? stage, List<UnlabelledStage> findings)
    {
        if (stage == null || stage.BuildOnly)
            return;

        foreach (string label in RequiredLabels.Where(label => !stage.Labels.Contains(label)))
            findings.Add(new UnlabelledStage(path, stage.Line, label));
    }

    // Reads the file system, not Git, so that it runs on the working tree and on checked-out snapshots alike. Hidden
    // directories hold worktrees and build artifacts, which carry copies of the real Dockerfiles.
    public static IReadOnlyList<UnlabelledStage> InspectTree(string root, out int filesScanned)
    {
        var findings = new List<UnlabelledStage>();
        var files = DockerfilesBelow(root).Order(StringComparer.Ordinal).ToList();

        foreach (string file in files)
        {
            string relativePath = Path.GetRelativePath(root, file).Replace('\\', '/');
            findings.AddRange(Inspect(relativePath, File.ReadAllText(file)));
        }
        filesScanned = files.Count;

        return findings;
    }

    private static IEnumerable<string> DockerfilesBelow(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory).Where(IsDockerfile))
            yield return file;

        foreach (string child in Directory.EnumerateDirectories(directory).Where(IsScanned))
        {
            foreach (string file in DockerfilesBelow(child))
                yield return file;
        }
    }

    private static bool IsScanned(string directory)
    {
        string name = Path.GetFileName(directory);

        return !name.StartsWith('.') && !SkippedDirectories.Contains(name, StringComparer.Ordinal);
    }

    private static bool IsDockerfile(string file)
    {
        string name = Path.GetFileName(file);

        return name == "Dockerfile" || name.StartsWith("Dockerfile.", StringComparison.Ordinal)
            || name.EndsWith(".Dockerfile", StringComparison.Ordinal);
    }

    public static int Run(string root)
    {
        var findings = InspectTree(root, out int filesScanned);
        foreach (var finding in findings)
            Console.Error.WriteLine($"{finding.Path}:{finding.Line}: stage without LABEL {finding.MissingLabel}=\"...\"");

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            success = findings.Count == 0,
            mode = "image-labels",
            files_scanned = filesScanned,
            findings
        }));
        return findings.Count == 0 ? 0 : 1;
    }
}
