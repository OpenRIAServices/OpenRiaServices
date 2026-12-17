using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

internal static class PublishingTests
{
    private static void Main()
    {
        Equal("Client,Server", string.Join(',', PreparePublish.ParseGroups(" Client, Server,client ")));
        foreach (string invalid in new[] { "", "All,Client", "Client,", "Clinet", "Client,,Server" })
        {
            Throws<ArgumentException>(() => PreparePublish.ParseGroups(invalid));
        }

        Equal("commit", PreparePublish.GetTagCommit("commit\trefs/tags/v1\n", "v1"));
        Equal("commit", PreparePublish.GetTagCommit("object\trefs/tags/v1\ncommit\trefs/tags/v1^{}\n", "v1"));
        Throws<InvalidOperationException>(() => PreparePublish.GetTagCommit("commit\trefs/tags/v10\n", "v1"));

        string build = """
            {
              "definition": { "id": 1 },
              "repository": { "id": "OpenRIAServices/OpenRiaServices", "type": "GitHub" },
              "status": "completed", "result": "succeeded",
              "sourceBranch": "refs/tags/v1", "sourceVersion": "commit"
            }
            """;
        using (JsonDocument valid = JsonDocument.Parse(build))
        {
            PreparePublish.ValidateBuild(valid.RootElement, "refs/tags/v1", "commit");
            Throws<InvalidOperationException>(() => PreparePublish.ValidateBuild(valid.RootElement, "refs/tags/v1", "retagged"));
        }
        foreach ((string from, string to) in new[]
        {
            ("\"id\": 1", "\"id\": 2"),
            ("OpenRIAServices/OpenRiaServices", "someone/fork"),
            ("GitHub", "TfsGit"),
            ("completed", "inProgress"),
            ("succeeded", "partiallySucceeded"),
            ("refs/tags/v1", "refs/heads/main")
        })
        {
            using JsonDocument invalid = JsonDocument.Parse(build.Replace(from, to));
            Throws<InvalidOperationException>(() => PreparePublish.ValidateBuild(invalid.RootElement, "refs/tags/v1", "commit"));
        }

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddPackage(zip, "OpenRiaServices.Client");
            AddPackage(zip, "OpenRiaServices.Client.Core");
            AddPackage(zip, "OpenRiaServices.Client.CodeGen");
            AddPackage(zip, "OpenRiaServices.Server");
            AddPackage(zip, "OpenRiaServices.Hosting.AspNetCore", "2.0.0");
            AddPackage(zip, "OpenRiaServices.Server.EntityFrameworkCore", "5.0.0");
            AddPackage(zip, "OpenRiaServices.Server.Authentication.AspNetMembership");
            AddPackage(zip, "OpenRiaServices.Hosting.Wcf");
            AddPackage(zip, "OpenRiaServices.EntityFramework");
            AddPackage(zip, "OpenRiaServices.T4");
            AddPackage(zip, "OpenRiaServices.ClientUnrelated");
            zip.CreateEntry("drop/ignored.symbols.nupkg");
            zip.CreateEntry("drop/ignored.snupkg");
            zip.CreateEntry("drop/testresults/results.trx");
        }
        buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true))
        {
            CheckGroup(zip, "Client", "OpenRiaServices.Client", "OpenRiaServices.Client.CodeGen", "OpenRiaServices.Client.Core");
            CheckGroup(zip, "Server", "OpenRiaServices.Hosting.AspNetCore", "OpenRiaServices.Server");
            CheckGroup(zip, "efcore", "OpenRiaServices.Server.EntityFrameworkCore");
            Equal(11, PreparePublish.SelectPackages(zip, ["All"]).Count);
            Equal(6, PreparePublish.SelectPackages(zip, ["Client", "Server", "EfCore"]).Count);
            Equal("2.0.0", PreparePublish.SelectPackages(zip, ["Server"])[0].Version);
        }
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.Entries.Single(e => e.FullName.Contains("Server.EntityFrameworkCore")).Delete();
        }
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true))
        {
            Throws<InvalidOperationException>(() => PreparePublish.SelectPackages(zip, ["Client", "EfCore"]));
        }
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            AddPackage(zip, "OpenRiaServices.Client", filename: "different-name.nupkg");
        }
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen: true))
        {
            Throws<InvalidOperationException>(() => PreparePublish.SelectPackages(zip, ["Client"]));
        }
        using var emptyBuffer = new MemoryStream();
        using (var created = new ZipArchive(emptyBuffer, ZipArchiveMode.Create, leaveOpen: true))
        {
        }
        using var emptyZip = new ZipArchive(emptyBuffer, ZipArchiveMode.Read);
        Throws<InvalidOperationException>(() => PreparePublish.SelectPackages(emptyZip, ["All"]));
        Console.WriteLine("Publishing preparation tests passed.");
    }

    private static void AddPackage(ZipArchive zip, string id, string version = "6.0.0", string? filename = null)
    {
        using Stream stream = zip.CreateEntry("drop/" + (filename ?? $"{id}.{version}.nupkg")).Open();
        using var package = new ZipArchive(stream, ZipArchiveMode.Create);
        using Stream nuspec = package.CreateEntry(id + ".nuspec").Open();
        XNamespace ns = "http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd";
        new XDocument(new XElement(ns + "package", new XElement(ns + "metadata",
            new XElement(ns + "id", id), new XElement(ns + "version", version)))).Save(nuspec);
    }

    private static void CheckGroup(ZipArchive zip, string group, params string[] expected)
    {
        Equal(string.Join(',', expected), string.Join(',', PreparePublish.SelectPackages(zip, [group]).Select(p => p.Id)));
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
