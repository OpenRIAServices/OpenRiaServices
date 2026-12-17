using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

/// <summary>Downloads release packages from the official Azure Pipelines tag build without rebuilding them.</summary>
internal static class PreparePublish
{
    private const string Repository = "OpenRIAServices/OpenRiaServices";
    private const string AzureApi = "https://dev.azure.com/OpenRiaServices/OpenRiaServices/_apis/build";

    private static async Task Main(string[] args)
    {
        if (args.Length != 3)
        {
            throw new ArgumentException("Usage: dotnet run --file NuGet/Prepare-Publish.cs -- <tag> <All|Client,EfCore,Server> <empty-output-directory>");
        }

        string tag = args[0];
        string[] groups = ParseGroups(args[1]);
        string destination = Path.GetFullPath(args[2]);
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
        {
            throw new InvalidOperationException("The output directory must be empty.");
        }

        await Git("check-ref-format", $"refs/tags/{tag}");
        string refs = await Git("ls-remote", "--exit-code", $"https://github.com/{Repository}.git",
            $"refs/tags/{tag}", $"refs/tags/{tag}^{{}}");
        string commit = GetTagCommit(refs, tag);

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        string branch = $"refs/tags/{tag}";
        string query = $"definitions=1&branchName={Uri.EscapeDataString(branch)}&statusFilter=completed&resultFilter=succeeded&queryOrder=finishTimeDescending&$top=1&api-version=7.1";
        using JsonDocument builds = JsonDocument.Parse(await client.GetStringAsync($"{AzureApi}/builds?{query}"));
        JsonElement[] matches = builds.RootElement.GetProperty("value").EnumerateArray().ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException($"No successful official Azure build exists for tag '{tag}'.");
        }

        JsonElement build = matches[0];
        ValidateBuild(build, branch, commit);
        int buildId = build.GetProperty("id").GetInt32();
        string buildUrl = $"https://dev.azure.com/OpenRiaServices/OpenRiaServices/_build/results?buildId={buildId}";

        using JsonDocument artifacts = JsonDocument.Parse(
            await client.GetStringAsync($"{AzureApi}/builds/{buildId}/artifacts?api-version=7.1"));
        if (!artifacts.RootElement.GetProperty("value").EnumerateArray().Any(a =>
            a.GetProperty("name").GetString() == "drop" && a.GetProperty("resource").GetProperty("type").GetString() == "Container"))
        {
            throw new InvalidOperationException($"Build {buildId} has no retained 'drop' build artifact.");
        }

        Console.WriteLine($"Downloading official build {buildId} ({commit}) for {tag}: {buildUrl}");
        string archivePath = Path.GetTempFileName();
        try
        {
            using (Stream download = await client.GetStreamAsync($"{AzureApi}/builds/{buildId}/artifacts?artifactName=drop&api-version=7.1&$format=zip"))
            using (FileStream file = File.Create(archivePath))
            {
                await download.CopyToAsync(file);
            }

            using ZipArchive archive = ZipFile.OpenRead(archivePath);
            IReadOnlyList<Package> packages = SelectPackages(archive, groups);
            Directory.CreateDirectory(destination);
            var summary = new StringBuilder($"## NuGet publication\n\nTag: `{tag}`\n\nCommit: `{commit}`\n\n[Official Azure build {buildId}]({buildUrl})\n\n| Package | Version |\n| --- | --- |\n");
            foreach (Package package in packages)
            {
                package.Entry.ExtractToFile(Path.Combine(destination, package.Entry.Name));
                string symbolPath = package.Entry.FullName[..^".nupkg".Length] + ".snupkg";
                ZipArchiveEntry? symbols = archive.GetEntry(symbolPath);
                symbols?.ExtractToFile(Path.Combine(destination, symbols.Name));
                Console.WriteLine($"{package.Id} {package.Version}");
                summary.AppendLine($"| {package.Id} | {package.Version} |");
            }

            string? summaryPath = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
            if (!string.IsNullOrEmpty(summaryPath))
            {
                await File.AppendAllTextAsync(summaryPath, summary.ToString());
            }
        }
        finally
        {
            File.Delete(archivePath);
        }
    }

    /// <summary>Validates the comma-separated package groups before any download.</summary>
    internal static string[] ParseGroups(string input)
    {
        string[] groups = input.Split(',', StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (groups.Any(g => !new[] { "All", "Client", "EfCore", "Server" }.Contains(g, StringComparer.OrdinalIgnoreCase))
            || (groups.Length > 1 && groups.Contains("All", StringComparer.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Choose All by itself, or a comma-separated combination of Client, EfCore and Server.");
        }
        return groups;
    }

    /// <summary>Resolves both lightweight and annotated tags from exact remote ref matches.</summary>
    internal static string GetTagCommit(string refs, string tag)
    {
        var entries = refs.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim().Split('\t'))
            .ToDictionary(parts => parts[1], parts => parts[0], StringComparer.Ordinal);
        if (!entries.TryGetValue($"refs/tags/{tag}^{{}}", out string? commit)
            && !entries.TryGetValue($"refs/tags/{tag}", out commit))
        {
            throw new InvalidOperationException($"Tag '{tag}' does not exist in {Repository}.");
        }
        return commit;
    }

    /// <summary>Rejects builds from another pipeline, repository, ref, or commit, and unsuccessful builds.</summary>
    internal static void ValidateBuild(JsonElement build, string branch, string commit)
    {
        if (build.GetProperty("definition").GetProperty("id").GetInt32() != 1
            || !string.Equals(build.GetProperty("repository").GetProperty("id").GetString(), Repository, StringComparison.OrdinalIgnoreCase)
            || build.GetProperty("repository").GetProperty("type").GetString() != "GitHub"
            || build.GetProperty("status").GetString() != "completed"
            || build.GetProperty("result").GetString() != "succeeded"
            || build.GetProperty("sourceBranch").GetString() != branch
            || !string.Equals(build.GetProperty("sourceVersion").GetString(), commit, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The Azure build is not a successful official build of the requested tag's current commit.");
        }
    }

    /// <summary>Selects by nuspec identity, not filenames, requiring every requested group to have packages.</summary>
    internal static IReadOnlyList<Package> SelectPackages(ZipArchive archive, string[] groups)
    {
        var packages = new List<Package>();
        foreach (ZipArchiveEntry entry in archive.Entries.Where(e => e.Name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)
            && !e.Name.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase)))
        {
            using var buffer = new MemoryStream();
            using (Stream stream = entry.Open())
            {
                stream.CopyTo(buffer);
            }
            buffer.Position = 0;
            using var package = new ZipArchive(buffer, ZipArchiveMode.Read);
            ZipArchiveEntry nuspec = package.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
            using Stream nuspecStream = nuspec.Open();
            using XmlReader reader = XmlReader.Create(nuspecStream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            XElement metadata = XDocument.Load(reader).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
            string id = metadata.Elements().Single(e => e.Name.LocalName == "id").Value;
            string version = metadata.Elements().Single(e => e.Name.LocalName == "version").Value;
            if (!id.StartsWith("OpenRiaServices.", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(version))
            {
                throw new InvalidOperationException($"Unexpected package identity in {entry.FullName}: {id} {version}.");
            }
            packages.Add(new Package(id, version, entry));
        }

        foreach (string group in groups)
        {
            if (!packages.Any(p => Matches(p.Id, group)))
            {
                throw new InvalidOperationException($"The artifact contains no packages for '{group}'. Nothing will be published.");
            }
        }
        Package[] selected = packages.Where(p => groups.Any(g => Matches(p.Id, g)))
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        if (selected.DistinctBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Count() != selected.Length
            || selected.DistinctBy(p => p.Entry.Name, StringComparer.OrdinalIgnoreCase).Count() != selected.Length)
        {
            throw new InvalidOperationException("The artifact contains duplicate package IDs or filenames.");
        }
        return selected;
    }

    private static bool Matches(string id, string group) => group.ToUpperInvariant() switch
    {
        "ALL" => true,
        "CLIENT" => IsFamily(id, "OpenRiaServices.Client"),
        "EFCORE" => IsFamily(id, "OpenRiaServices.Server.EntityFrameworkCore"),
        "SERVER" => id.Equals("OpenRiaServices.Server", StringComparison.OrdinalIgnoreCase)
            || IsFamily(id, "OpenRiaServices.Hosting.AspNetCore"),
        _ => throw new ArgumentException($"Unknown package group: {group}.")
    };

    private static bool IsFamily(string id, string prefix) => id.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || id.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> Git(params string[] args)
    {
        var startInfo = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }
        using Process process = Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {args[0]} failed: {await error}");
        }
        return await output;
    }

    /// <summary>A selected package and its unchanged entry in the official artifact.</summary>
    internal sealed record Package(string Id, string Version, ZipArchiveEntry Entry);
}
