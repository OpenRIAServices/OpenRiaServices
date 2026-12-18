# Contributing to OpenRiaServices

For general contribution guidelines please look at the wiki at https://github.com/OpenRIAServices/OpenRiaServices/wiki/Contribution-Guidelines

# General feedback or discussions

Create a new discussion at [GitHub](https://github.com/OpenRIAServices/OpenRiaServices/discussions)

# I've found a bug or have a feature request

Feel free to post an issue [here on GitHub](https://github.com/OpenRIAServices/OpenRiaServices/). 
Please have a look at the good bug filing template for asp.net  found at [https://github.com/aspnet/Home/wiki/Functional-bug-template](https://github.com/aspnet/Home/wiki/Functional-bug-template)

# First steps in contributing code or other content

Download the code, compile and have a look around.
There are several [sample projects in Samples repository](https://github.com/OpenRIAServices/Samples) to play around with

What to contribute with:

* If you are starting you can look for issues marked as Up For Grabs or which looks simple.
* If you find an issue which you want to provide a fix for then please do add a comment that you want to or will investigate it. 
* The documentation is currently very sparse and lacking, please feel free to contribute.  You can always post issues with proposed documentation.
* Not all tests currently run and some are non-trivial to get going, so any help in getting more tests passing or improving the getting started experience are welcome.

# Code style

Try to follow the existing coding style.
Make sure that you can compile the project with your changes using release build without any new compilation warning.

We generally try to follow [Microsoft .NET Framework Design Guidelines](https://docs.microsoft.com/en-us/dotnet/standard/design-guidelines/)

## Conditional compilation

Server libraries and tooling target .NET 10 or later. Keep `NET` and `NETFRAMEWORK` guards only in files also compiled by .NET Framework projects, including linked client sources and shared test helpers. Check project `Compile` items rather than relying on a file's directory.

## Tooling dependencies

Keep code-generation MSBuild package references on `18.0.*`, the first .NET 10 SDK band, so the tasks work with all supported .NET 10 SDKs. Tests use the same references and load runtime MSBuild assemblies through `Microsoft.Build.Locator`. TestHost must match the target framework (`10.0.*` for `net10.0`). Other test-only packages can use the latest stable version compatible with their target frameworks, including .NET Framework where needed.

Keep EF Core dependencies in sync with target so .net10 target ef core 10.0.*.

## Packaging

Run `NuGet\Pack-All.ps1 -Configuration Release` to pack the solution and the remaining Full Client and CodeGen nuspecs. Use `-NoBuild` after a Release build, and `-Version <version>` to set all package and internal dependency versions. CI supplies `GitVersion.SemVer`.
Client.Core bundles both client assemblies from the OpenRiaServices.Client.DomainClients.Http project
T4 bundles the tools assembly.

## Publishing to NuGet.org

The **Publish NuGet packages** GitHub Actions workflow (`.github/workflows/publish-nuget.yml`)
publishes existing packages from the official Azure pipeline (definition **1**), without rebuilding.
Run the workflow from **main** and enter an existing Git tag, such as `v5.11.0`.
It finds the latest successful build of `refs/tags/<tag>` and checks that its commit matches the
current GitHub tag, including annotated tags. Branch builds, PR builds, failed builds and
expired/missing artifacts cannot be used. There is no fallback to another ref or build.

The `packages` input accepts `All` or comma-separated groups, such as `Client,Server`.
Selection uses the package ID inside each `.nupkg`:

| Group | Included package IDs |
| --- | --- |
| `All` | All `OpenRiaServices.*` packages in the build, including legacy packages and tools |
| `Client` | `OpenRiaServices.Client` and `OpenRiaServices.Client.*` |
| `EfCore` | `OpenRiaServices.Server.EntityFrameworkCore` and its subpackages |
| `Server` | `OpenRiaServices.Server`, `OpenRiaServices.Hosting.AspNetCore` and its subpackages |

`Server` does not include EF Core, legacy hosting or authentication packages; choose `Server,EfCore`
for both server groups. Every requested group must match at least one package.
Packages keep the versions from the Azure build; these may differ between package families.
Matching `.snupkg` files are included when present. Existing versions are skipped so a partially
completed publication can be retried.

Before the first publication:

1. Create a GitHub environment named **nuget.org**, restrict deployment branches to **main**, and
   configure required reviewers. Review the preparation job's build link, commit and package/version
   summary before approving publication.
2. Set the environment secret **NUGET_USER** to the NuGet.org profile name, not an email address.
3. Configure a [NuGet.org trusted publishing policy](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing#github-actions)
   with owner **OpenRIAServices**, repository **OpenRiaServices**, workflow file **publish-nuget.yml**
   (filename only), and environment **nuget.org**. Grant the policy the package scopes needed for the
   chosen groups, including permission to create new packages when required.

The publishing job obtains a short-lived API key using GitHub OIDC (`NuGet/login`).
No Azure PAT or long-lived NuGet API key is needed; the Azure project and artifacts are public.
Merge the workflow to main before running it; entering a tag does not create the tag or queue an
Azure build. Wait for the official tag build to succeed first.

The preparation script can also download and inspect packages locally, without publishing:

```shell
dotnet tool restore
dotnet cake NuGet/Publish.cake --tag=v5.11.0 --packages=Client,Server --output=./publish-preview
```

This uses Cake and C#, requires Git and the .NET 11 SDK, and the output directory must be empty.
Run the focused preparation checks with `dotnet cake NuGet/Publish.cake --target=Test`.

## Comments

All new public, protected and internal methods should be documented, using standard "{{///}}" comments.
Make sure that you can compile the project with your changes using release build without any new compilation warning.

# Commit messages

* Make sure that the first line always contains a short **descriptive** summary of the changes.
* The remainting rows can be used to provide more details about the changes.
* You can use "Fix # BUG TITLE" if bug title is describing and the contribution is a "small" one-commit pull request
* If the commits 

Example of a commit message for a fix which only containst a single commit:
```
Fix #X THE BUG DESCRIPTION /summary of changes
 Commit detail 1
 Commit detail 2
 Commit detail 3
```

For multi part commits, it is a good idea to embed the issue number in the commit message, but it is not mandatory at the moment.
```
[Issue #232](Issue-#232) Short summary of changes
 Commit detail 1
 Commit detail 2
 Commit detail 3
```

# Tests

Please take your time and add test for any new functionality added.

The test projects run on [Microsoft.Testing.Platform](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-intro) (MTP) instead of VSTest.
Each test project therefore sets `EnableMSTestRunner` and `OutputType=Exe` and does *not* reference `Microsoft.NET.Test.Sdk`.
The MTP extensions used (trx report, crash dump and hang dump) are added centrally by `src/Directory.Build.targets`.

`src/global.json` selects the `Microsoft.Testing.Platform` runner for `dotnet test`, so `dotnet test` has to be run from the `src` folder:

```powershell
cd src
dotnet test --solution OpenRiaServices.slnx --configuration Release
```

A single test project can be run with `dotnet test --project <path to csproj>`, or by simply starting the built `.exe`/`dll`.
Useful options are `--filter`, `--list-tests`, `--report-trx` and `--max-parallel-test-modules 1` (to disable running test modules in parallel).

## GitHub Actions build validation

The [Build validation workflow](.github/workflows/build-validation.yml) runs on pull requests and can be started from the Actions tab. It does not run on pushes or on a schedule. Azure Pipelines remains in place during the rollout; once the new check is verified, switch branch protection to **Windows build and test** before retiring Azure Pipelines.

The workflow builds and tests on Windows with SQL LocalDB. The Microsoft.Testing.Platform `--report-gh` option adds a job summary and annotations for failed and skipped tests. Download TRX reports, coverage XML, and any diagnostic files from the `test-results` artifact. The workflow checks NuGet packaging without publishing packages, and manual runs also upload a `nuget-packages` artifact.

To enable SonarCloud, configure the GitHub Actions secret `SONAR_TOKEN` for the existing SonarCloud project and use CI-based analysis in the project's SonarCloud settings. Manual runs and same-repository pull requests submit analysis when the secret is available. Fork pull requests still build, test, and collect coverage without SonarCloud credentials. The SonarCloud quality gate is reported but does not fail build validation.

# Changelog and documentation updates

Please update documentation as part of the same change whenever you add a feature or make a notable behavior change.

In particular:

- Record notable changes in `D:\a\OpenRiaServices\OpenRiaServices\Changelog.md`.
- Follow the existing changelog structure, which is based on Keep a Changelog style release notes.
- Keep Semantic Versioning in mind when documenting changes. Packages such as AspNetCore and EntityFrameworkCore use explicit `major.minor.patch` versioning, so changelog text should make the impact of the change clear.
- Update the most relevant project `README.md` when adding or changing a feature, especially for getting started, setup, usage instructions, and compatibility notes.
- When documenting a new feature, explain how it is used and, when relevant, why or when the feature should be used.


# Debugging Open RIA Services Code Generation

If you need to debug the code generation process (for example, when troubleshooting code generation failures), follow these steps:

## Prerequisites

- Visual Studio with debugger
- Your OpenRiaServices source code compiled locally
- PDB files generated alongside your assemblies (ensure Debug configuration is used)

## Steps to Debug Code Generation

### 1. Build OpenRiaServices Locally

Build the OpenRiaServices solution in Debug mode to generate assemblies with their corresponding PDB files. The PDB files are essential for the debugger to map the execution to your source code.

### 2. Copy Assemblies and PDB Files

You need to replace the OpenRiaServices assemblies in your project with your locally built versions.
The most reliable method is to replace files in NuGet package cache:

1. Locate your NuGet packages folder:
   - Global packages folder (most common): `%USERPROFILE%\.nuget\packages` (Windows) or `~/.nuget/packages` (Linux/Mac)
   - You can find the exact location by running: `dotnet nuget locals global-packages --list`

2. Navigate to the OpenRiaServices package folders, for example:
   - `%USERPROFILE%\.nuget\packages\openriaservices.codegen\{version}\`
   - `%USERPROFILE%\.nuget\packages\openriaservices.domainservices.tools.texttemplate\{version}\` (if using text templating)

3. Within each package folder, navigate to the appropriate runtime/lib folder (e.g., `lib\net6.0\` or `tools\`)

4. Replace the DLL , and PDB files with your locally built versions.

**Option B: Use explicit references (Alternative)**

1. Remove the OpenRiaServices NuGet package references from your project
2. Add direct assembly references to your locally built OpenRiaServices DLLs

### 3. Set Breakpoints

Open the OpenRiaServices source code in Visual Studio and set breakpoints in the code generation logic you want to debug. Common places to set breakpoints:

- Code generation entry points
- Error handling code
- Logging methods (especially in `ILoggingService` implementations)
- T4 template processing code (if using text templating)

### 4. Attach Debugger

Code generation typically runs during the build process.

1. Start your build process
2. Quickly attach the Visual Studio debugger to the process performing code generation:
   - For MSBuild: Attach to `MSBuild.exe` or `dotnet.exe`
   - For Visual Studio builds: Attach to `devenv.exe` or the relevant build process
3. **To make debugging a lot easier**, you can add `System.Diagnostics.Debugger.Launch()` in the code generation entry point to automatically prompt for debugger attachment

### 5. Trigger Code Generation

Rebuild your project to trigger code generation (you can delete the `obj` folder and do a normal build).
If everything is set up correctly, your breakpoints should be hit.

## Troubleshooting Tips for code generation

- **Breakpoints not hit**: Ensure PDB files are present alongside DLLs and that they match the DLL version. 
Add  `System.Diagnostics.Debugger.Launch()` to the entry point.
- **Wrong source code shown**: The PDB files contain paths to source code; ensure the source code is at the expected location
- **Clean solution**: Sometimes you need to  delete the `obj` folder of the client project or clean the solution to ensure a new code generation is triggered
- **Check build output**: Look for warnings about PDB files not matching or not being found
- **Multiple processes**: Build processes may spawn multiple MSBuild instances; you may need to attach to the correct child process

## Additional Resources

- [Code Generation Settings](https://github.com/OpenRIAServices/OpenRiaServices/wiki/Code-Generation-Settings)
