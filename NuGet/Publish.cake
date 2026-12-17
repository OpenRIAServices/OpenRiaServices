var target = Argument("target", "Prepare");

Task("Prepare")
    .Does(() =>
{
    var arguments = new ProcessArgumentBuilder()
        .Append("run --file")
        .AppendQuoted(MakeAbsolute(File("./Prepare-Publish.cs")).FullPath)
        .Append("--")
        .AppendQuoted(Argument("tag", EnvironmentVariable("RELEASE_TAG") ?? ""))
        .AppendQuoted(Argument("packages", EnvironmentVariable("PACKAGE_GROUPS") ?? "All"))
        .AppendQuoted(Argument("output", EnvironmentVariable("PACKAGE_DIRECTORY") ?? "./publish-preview"));
    var exitCode = StartProcess("dotnet", new ProcessSettings
    {
        Arguments = arguments,
        WorkingDirectory = MakeAbsolute(Directory(".."))
    });
    if (exitCode != 0)
    {
        throw new CakeException("Package preparation failed.");
    }
});

Task("Test")
    .Does(() => DotNetRun("./Publishing.Tests/Publishing.Tests.csproj"));

RunTarget(target);
