# GameHelper2

GameHelper2 is a Windows x64 .NET overlay application with a plugin-based architecture. The main executable reads data from a running game process, renders an ImGui/ClickableTransparentOverlay UI, and loads plugins from the runtime `Plugins` directory.

This guide covers building and running GameHelper in Visual Studio, [installing third-party plugins](#third-party-plugins), and [developing and publishing plugins](#developing-a-plugin).

## Required Tools

Install these items before opening the project:

- [Visual Studio](https://visualstudio.microsoft.com/downloads/) for Windows. Visual Studio Community is enough.
- Visual Studio workload: [.NET desktop development](https://learn.microsoft.com/en-us/visualstudio/install/workload-component-id-vs-community?view=visualstudio).
- [.NET 10 SDK for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The Desktop Runtime alone is not enough for compiling; the SDK is required.
- The project source code. You can download it as a ZIP from the repository page, use [GitHub Desktop](https://desktop.github.com/), or use Visual Studio's `Clone a repository` screen.

If Visual Studio reports that `net10.0-windows` is not supported, update Visual Studio and install the .NET 10 SDK from the link above.

## Project Settings

- Solution file: [`GameOverlay.sln`](GameOverlay.sln)
- Target framework: `net10.0-windows`
- Runtime identifier: `win-x64`
- Build platform shown in Visual Studio: `Any CPU`
- Actual output architecture: x64
- Main application project: [`GameHelper/GameHelper.csproj`](GameHelper/GameHelper.csproj)
- Launcher project: [`Launcher/Launcher.csproj`](Launcher/Launcher.csproj)
- Shared runtime setting: [`Directory.Build.props`](Directory.Build.props)
- NuGet package configuration: [`NuGet.config`](NuGet.config)

The solution platform is named `Any CPU`, but the projects set `PlatformTarget` to `x64` and the repository sets `RuntimeIdentifier` to `win-x64`.

## Open The Project

1. Start Visual Studio.
2. Choose `Open a project or solution`.
3. Select [`GameOverlay.sln`](GameOverlay.sln) from the repository root.
4. Wait for Visual Studio to finish loading the solution.
5. If Visual Studio asks whether to restore NuGet packages, allow it.

Open the solution file, not an individual `.csproj` file. Building only the main project can skip the launcher and plugin copy steps.

## Restore Packages

Visual Studio usually restores packages automatically. If it does not:

1. In `Solution Explorer`, right-click the solution `GameOverlay`.
2. Select `Restore NuGet Packages`.
3. Wait until the restore operation finishes without errors.

Keep [`NuGet.config`](NuGet.config) in the repository root. The project uses it during package restore.

## Build In Visual Studio

1. In the Visual Studio toolbar, select `Release`.
2. Keep the platform as `Any CPU`.
3. Open the top menu `Build`.
4. Select `Rebuild Solution`.
5. Wait for `Build succeeded` in the Output window.

For normal use, build `Release`. Use `Debug` only when developing or debugging the code.

## Expected Build Output

After a successful `Release` build, the runnable application is created here:

```text
GameHelper\bin\Release\net10.0-windows\win-x64\
```

That folder should contain files such as:

```text
GameHelper.exe
Launcher.exe
GameHelper.dll
GameOffsets.dll
cimgui.dll
Plugins\
```

The `Plugins` folder should contain the built plugin folders:

```text
Plugins\AutoHotKeyTrigger\
Plugins\HealthBars\
Plugins\PreloadAlert\
Plugins\Radar\
```

## Run The Program

Recommended launch method:

1. In File Explorer, open:

```text
GameHelper\bin\Release\net10.0-windows\win-x64\
```

2. Double-click `Launcher.exe`.
3. If Windows asks for administrator permission, accept it.

You can also start `GameHelper.exe` directly from the same folder, but `Launcher.exe` is the intended entry point because it prepares and starts GameHelper.

Do not run `Launcher.exe` from `Launcher\bin\...` unless you know what you are doing. The launcher expects to be next to `GameHelper.exe`; the correctly copied launcher is in the `GameHelper\bin\<Configuration>\net10.0-windows\win-x64\` folder.

If the target game is running as administrator, start GameHelper as administrator too. The application manifest requests administrator privileges for the main executable.

## GameHelper updates

Open **Settings → Updates** to check for a stable release or download the latest version. After a verified download, select **Restart now** to install it immediately or wait until your next launch. Startup checks and automatic downloads are opt-in. Scheduled checks run at most once per 24 hours, including failed attempts. Manual checks are always available before a download is staged.

To stage a release manually, put one unmodified `GameHelper2_vX.Y.Z.zip` from [Gordin/GameHelper2 releases](https://github.com/Gordin/GameHelper2/releases) in `Updates\` beside `GameHelper.exe`. The next start checks the exact tag and asset against GitHub, even with automatic checks off. This requires internet access. An unverified ZIP stays in place for inspection or removal. Remove it to stop retries.

The updater requires a newer stable version and an ECDSA P-256 signature from a key embedded in your installed build. The signed manifest binds the version, filename, size, product, channel and SHA-256 to the publisher. Both GitHub's digest and the ZIP must match. GameHelper verifies the file before opening it as an archive and keeps it locked through extraction. The initial install, signing machine and local backup must be trusted. Keep the installation in a directory you control.

After verification, GameHelper closes, saves the files it will replace, installs the release and restarts. **Restore backup and restart** restores those files and removes files added by the update. A restore consumes the backup. **Clear backup** deletes it without changing the installed version. Core settings, plugin config folders and unrelated files stay in place. The backup covers one update and is not a full copy of your settings.

Maintainers should publish a stable `vX.Y.Z` tag matching the three-part assembly version with exactly one `GameHelper2_vX.Y.Z.zip` asset containing the `GameHelper\` folder. After a Release build, run `pwsh -NoProfile -File tools/Test-GameHelperUpdater.ps1` with PowerShell 7.6 or later. Add `-Live` to test against the current GitHub release in a temporary directory.

### Test updates locally

From the repository root, use PowerShell 7.6+, Python 3.10+ on PATH, Git and the .NET 10 SDK. Run one of these commands.

```powershell
# Interactive overlay
pwsh -NoProfile -File tools/Start-LocalUpdateTest.ps1

# Interactive failure simulation
pwsh -NoProfile -File tools/Start-LocalUpdateTest.ps1 -Scenario WrongSigningKey

# Automated download, install, restart, restore and failure tests
pwsh -NoProfile -File tools/Start-LocalUpdateTest.ps1 -Automated
```

The harness builds the current version and the next patch version in a temporary directory. It uses the committed solution project list and working-tree source files, disposable signing keys and a loopback-only release server. Test builds run as the current user. Production builds have no local endpoint setting. No release is published.

For interactive testing, use **Settings → Updates → Check now → Download latest** in the window marked **LOCAL UPDATE TEST**. Click **Restart now**, or exit the test overlay and press Enter in the terminal. The worker installs the update and restarts the overlay. Try **Restore backup and restart** to return to the original build. Exit the test overlay and type **q** to stop the server and remove the temporary files. Failed runs leave the printed test directory for diagnosis.

Scenarios are `Valid`, `CorruptZip`, `InvalidSignature`, `WrongSigningKey`, `MissingSignature`, `ModifiedManifest`, `Offline` and `OlderRelease`. Automated mode drives the updater without rendering ImGui. It also checks the daily limit, tampering after download, rollback on a locked file, settings preservation and backup deletion.

### Release signing for maintainers

Before tagging the first signed build, run this once from the repository root with PowerShell 7.6 or later.

```powershell
pwsh -NoProfile -File .\tools\Sign-GameHelperRelease.ps1 -Initialize
dotnet build GameOverlay.sln -c Release
```

Back up the encrypted PKCS#8 private key at `$HOME\.gamehelper-signing\release-private.pem` separately from its passphrase. Commit the public key list in `GameHelper/Updates/ReleaseKeys.txt` before tagging. Each line is a base64-encoded SubjectPublicKeyInfo. Empty lists reject all updates. Never commit private keys or passphrases.

Run `create_release.bat vX.Y.Z` from a trusted checkout. Enter the signing passphrase locally and upload the ZIP, matching `.manifest.json` and binary `.manifest.sig` together. The signature covers the exact compact UTF-8 manifest bytes using SHA-256 and 64-byte IEEE P1363 encoding. Do not edit the manifest after signing.

For planned rotation, use `-Initialize -KeyPath "$HOME\.gamehelper-signing\next.pem"` to append another public key. Ship a transition release trusting both keys, signed with the old key. After adoption, securely archive the old private key, put the new one at the default path and remove the old public key from subsequent builds. Users who missed the transition need a trusted manual upgrade.

## Third-party plugins

1. Open **Settings → Plugins → Add from GitHub**. Paste the public repository URL, such as `https://github.com/YourGitHubName/Example`, then choose **Add**. If prompted, select **Use DLL** to install a published release.
2. Read the name, version and repository in the confirmation window before installing. Only install releases from authors you trust. Plugins can execute code with GameHelper's permissions during loading, even before you enable them.
3. Enable the plugin in its row. Later, choose **Check for updates** and use **Update** on each plugin you want to replace. Each install or update requires confirmation.

- **Check for updates** queries the latest stable GitHub release for DLL installs and fetches changes for Git checkouts. **Check on start** is optional and runs at most once every 24 hours. Neither action installs anything.
- **Remove link** stops update checks and keeps the installed plugin. Bundled plugins update with GameHelper.
- DLL updates preserve `config/` and replace the rest of the plugin folder. GameHelper keeps the previous installation under `PluginInstallWork/previous-<name>/` and attempts to restore it if the replacement fails to load or start.
- If checks, installs or updates fail together, the Plugins tab lists the reasons in one popup. Click **Blocked** or **Failed** to reopen a plugin's details, or choose **Open log** for diagnostics.
- **GH version** shows the version the DLL was built against. A match with the running GameHelper is green. A different build version turns the row yellow. Red **unknown** means no build version is available.
- For Git plugins, a second number in parentheses shows `gameHelper.min` from the checkout's `plugin.json`, when present. Its color is independent. For example, on GameHelper 3.0.8, a green `3.0.8` followed by a yellow `(3.0.7)` means the DLL matches and the author supports versions starting at 3.0.7.
- Installing, updating and loading use the compatibility range in `plugin.json`. A different build version alone triggers a warning. A plugin that explicitly excludes the running GameHelper version stays unloaded, and you can still check for a compatible release.

### Working from plugin source

Run a **Debug** build from inside your GameHelper Git checkout with Git for Windows and the .NET SDK on `PATH`. Under **Settings → Plugins → Add from GitHub**, enter the repository URL and choose **Use DLL** for the release workflow or **Use Git** to build from source. For an existing updater link, click **Use Git** in its Updates column. Release builds and standalone Debug copies keep the DLL workflow.

At startup and on **Reload all plugins**, GameHelper also discovers existing projects listed in `GameOverlay.sln` as `Plugins\<Name>\<Name>.csproj`. Each needs its own Git checkout with a GitHub `origin` (HTTPS or SSH). Discovery reads local metadata only. It skips bundled projects and junctions, and respects links you added manually. **Remove link** keeps a discovered repository out of future scans. To restore it, use **Add from GitHub → Use Git**.

**Only link projects you trust.** Opening or building a project can execute code. A release is optional for Git installs. The repository needs one root-level `.csproj` that references `GameHelper.csproj`. Its project name determines the plugin folder. GameHelper clones into `Plugins\<Name>` or reuses a matching Git checkout, then adds the project to `GameOverlay.sln`. Keep that solution change local. For older projects without `PluginRepository`, the shared Debug build uses the URL saved under `configs\plugin-sources\` in the main checkout to stage a fresh manifest.

1. After adding or switching, build `GameOverlay.sln` in Debug and choose **Reload all plugins**. The existing DLL and settings stay in place until you build.
2. **Check** and **Check for updates** run `git fetch` for linked source projects. A count shows how many commits the current branch is behind its upstream on `origin`.
3. **Pull** fast-forwards that branch. GameHelper never stashes or discards your edits. If Git refuses the pull, the popup shows Git's reason. Resolve the issue in the plugin checkout and check again.
4. Build and reload again after pulling. **Remove link** stops updater checks and leaves the checkout, solution entry and local build settings in place.

## Developing a plugin

A plugin lives in its own repository at `Plugins/<Name>/`. The [sample template](Plugins/SamplePluginTemplate/Changeme) supplies a working settings page, a small overlay, localization, and automatic packaging. You need the GameHelper source tree and .NET 10 SDK. Run the commands below in PowerShell from the GameHelper repository root.

### Create and run your first plugin

With Git and the .NET SDK on `PATH`, run this command from the GameHelper root. Replace `Example` with a unique C# class name and `YourGitHubName` with your GitHub user or organization.

```powershell
.\tools\New-Plugin.ps1 Example -Owner YourGitHubName
```

The [setup script](tools/New-Plugin.ps1) installs this checkout's template, creates `Plugins\Example`, initializes its own Git repository, sets `origin` to `https://github.com/YourGitHubName/Example.git`, adds the project to the local solution and builds Debug. It leaves all changes local. If just the build fails, fix the error and rerun `dotnet build GameOverlay.sln -c Debug`. The script refuses to overwrite an existing folder.

1. Launch `GameHelper\bin\Debug\net10.0-windows\win-x64\Launcher.exe`.
2. Open **Settings → Plugins**, enable **Example**, then open **Example** in the sidebar. Turn on **Show greeting** to see the plugin draw text.
3. Edit `Plugins\Example\ExampleCore.cs`, rebuild the solution, and choose **Reload all plugins**. GameHelper loads managed DLLs from memory so you can replace them between reloads. A change to GameHelper itself requires a rebuild and restart.

Keep the solution entry local to your GameHelper checkout. Create the corresponding empty public GitHub repository before the first push. If its name differs from the plugin's, update both `PluginRepository` in the project file and the plugin's Git `origin`. Run plugin Git commands inside `Plugins\Example` or use `git -C .\Plugins\Example` from the GameHelper root.

For an existing repository, use [the Git workflow](#working-from-plugin-source) or clone into `Plugins\Example` and run `dotnet sln GameOverlay.sln add .\Plugins\Example\Example.csproj --solution-folder Plugins` followed by `dotnet build GameOverlay.sln -c Debug`.

### Implement the plugin

Keep one sealed class derived from `PCore<TSettings>` per plugin assembly. The settings class implements `IPSettings` and needs a public parameterless constructor. Keep the plugin constructor free of side effects. GameHelper creates instances even when a plugin is disabled.

| Hook | What to do |
| --- | --- |
| `OnEnable(bool isGameOpened)` | Load settings and start work. The game may still be closed. |
| `DrawUI()` | Draw the overlay each frame. Read game state through `GameHelper.Core` and avoid blocking I/O. |
| `DrawSettings()` | Draw ImGui controls for the selected settings page. |
| `SaveSettings()` | Persist user data under `Path.Join(DllDirectory, "config")`. Only this folder survives updates. |
| `OnDisable()` | Unsubscribe events and release resources so the plugin can reload. |

Use `DllDirectory` for asset paths. In-memory assemblies have an empty `Location`. Use `StartCoroutine` on the render thread and pass `DisableToken` to background work. The host cancels both during disable or reload. `Logger.Info`, `Logger.Warning`, and `Logger.Error` write to **Plugins → Open log**.

Keep English text in `Localization/en-US.json`. The `plugin.description` key supplies the plugin description in the settings window and release metadata. Use `PluginText.T`, `F`, `Label`, and `Title` with matching English fallbacks. See the [localization guide](GameHelper/Localization/README.md).

### Enable automatic packaging on an existing project

The template already sets this up. For another plugin, keep the project directly under `Plugins\<Name>` with matching folder, project, and assembly names. Include these settings in its SDK-style project file.

```xml
<PropertyGroup>
  <TargetFramework>net10.0-windows</TargetFramework>
  <PlatformTarget>x64</PlatformTarget>
  <Version>1.0.0</Version>
  <PluginRepository>https://github.com/YourGitHubName/Example</PluginRepository>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="..\..\GameHelper\GameHelper.csproj" Private="false" />
</ItemGroup>
```

`PluginRepository` opts the project into [the shared build targets](Plugins/Directory.Build.targets). Remove the old runtime `CopyFiles` target and any hand-maintained manifest copy steps. Keep the SDK's default assembly version derived from `Version`. Optionally set `<PluginConflicts>OtherPlugin;AnotherPlugin</PluginConflicts>` to prevent simultaneous activation.

- Put static files under `Assets/` and translations under `Localization/`. The build includes these automatically. The build also picks up private copy-local DLLs. GameHelper supplies shared assemblies. Use managed dependencies.
- For other paths, declare the files as project items copied to output. For example, put `<None Update="Data\**\*" CopyToOutputDirectory="PreserveNewest" />` inside an `ItemGroup`.
- Packaging uses the current build's file list. It excludes the root `config/`, old manifests, host DLLs, logs, and debug symbols. Review the ZIP before publishing, especially if you add broad file patterns.

### Build and publish a release

**Change the plugin project's `Version` once per release.** Use `major.minor` or `major.minor.patch`. For example, `1.2` and `1.2.0` are the same release. The next update needs a higher version, such as `1.2.1`. The build generates the manifest, checks the DLL's assembly name and version, and validates the finished ZIP using the updater's own code. Changing only the version in `plugin.json` fails validation.

| Value | Set it in | Example |
| --- | --- | --- |
| Plugin version | `<Version>` in the plugin project | `1.2` generates manifest version `1.2.0`, assembly version `1.2.0.0` and release tag `v1.2.0` with the publishing helper |
| GameHelper build version | Recorded automatically in the DLL's assembly references | A DLL built against GH 3.0.8 can still run on GH 3.0.9 |
| Supported GameHelper versions | Optional project properties below | Set a minimum when you start using a newer API |

By default, the build sets `gameHelper.min` to the GameHelper version used for the build and leaves `gameHelper.max` open. To declare a different tested range, set either or both properties in the plugin project's `PropertyGroup`.

```xml
<PluginGameHelperMin>3.0.8</PluginGameHelperMin>
<PluginGameHelperMax>3.0.999</PluginGameHelperMax>
```

Both bounds are inclusive. The example allows GameHelper 3.0.8 through 3.0.999. Omit the maximum to allow later versions, including 3.1.0. A two-part maximum such as `3.0` means exactly `3.0.0` as the upper limit. Wildcards such as `3.0.*`, prerelease suffixes and four-part manifest versions are unsupported. In a hand-written manifest, a missing or empty bound leaves that side unrestricted.

```powershell
dotnet build GameOverlay.sln -c Release
```

Both configurations stage the plugin for local use. Release also produces two files under `Plugins\Example\bin\PluginRelease\`.

| Release asset | Purpose |
| --- | --- |
| `plugin.json` | Lets the updater check compatibility without downloading the full package. |
| `Example.zip` | Contains the DLL, the same manifest, private dependencies, and assets. |

**Publish with GitHub CLI.** Commit the source and version bump in the plugin repository. Keep `bin/` and `obj/` ignored. The [publishing helper](tools/Publish-Plugin.ps1) requires a clean plugin commit, builds the full solution, and checks that both files were freshly generated. The preview runs locally. Before publishing, push the plugin commit and sign in with `gh auth login`. The helper checks the commit on GitHub, then creates the tag and release with both assets. Run the preview and choose one publication mode.

```powershell
# Preview locally without creating a tag or release
.\tools\Publish-Plugin.ps1 Example -WhatIf

# Create a draft on GitHub for review
.\tools\Publish-Plugin.ps1 Example -Draft

# Or publish directly
.\tools\Publish-Plugin.ps1 Example
```

**Publish manually.** Create a stable GitHub release on the plugin commit with a matching tag such as `v1.2` or `1.2.0`. Attach both generated files, with exactly one ZIP, and publish it as the latest release. Drafts and prereleases are for testing and will not be selected by the updater.

### Migrating a hand-packaged plugin

1. Move the version from `plugin.json` into the project file and set `PluginRepository` to the public GitHub URL. Remove any pinned `AssemblyVersion` that prevents the DLL from following `Version`.
2. Transfer any supported bounds, conflicts and asset copy rules to the project as described above. Replace wildcard maxima with a tested numeric limit or leave the upper bound open.
3. Remove obsolete packaging targets and build Release. Use the generated files directly. If you keep a source `plugin.json`, Git users see its declared minimum in parentheses, so keep it current.

For custom packaging, the updater accepts a manifest attached to the release or, if absent, `plugin.json` in the root of the **tagged commit**. The ZIP must contain a matching manifest and `<Name>.dll`, either at the archive root or together inside `<Name>/`. The manifest must include `name`, `version` and `repository`. A package may include private dependencies and assets. Exclude `config/`. GitHub must report the ZIP's SHA-256 digest. Limits are 100 MiB compressed, 256 MiB expanded, 4,096 entries and 64 KiB per manifest.

### Verify installation and updates

Use a separate GameHelper installation with the same core version to avoid replacing your development build. Add the public repository URL under **Settings → Plugins → Add from GitHub**, confirm the installation, and enable the plugin. Save a setting. After the next release, choose **Check for updates → Update** and verify the setting survives.

Test your plugin after GameHelper updates. An open range allows loading across versions, but API changes can still cause runtime errors. If you need a fix, rebuild and publish with a new plugin version. The updater checks the latest stable release only. The tag, manifest and plugin DLL versions must agree. GitHub's SHA-256 digest verifies the downloaded ZIP's integrity. Authors remain responsible for their releases.

### Verify changes to GameHelper's updater

If you change the updater or shared build targets, run these checks from the GameHelper root with PowerShell 7.6 or later and Git. Each script runs in a fresh process with disposable plugins or local Git repositories. No GitHub account or running game is needed.

```powershell
dotnet build GameOverlay.sln -c Release
pwsh -NoProfile -File .\tools\Test-PluginUpdater.ps1
pwsh -NoProfile -File .\tools\Test-PluginGit.ps1 -Configuration Release
dotnet build GameOverlay.sln -c Debug
pwsh -NoProfile -File .\tools\Test-PluginGit.ps1 -Configuration Debug
```

## Solution Projects

The default solution builds the following projects. Keep third-party plugin entries in your local solution.

- `GameHelper` - main overlay executable.
- `GameOffsets` - game offset/native structure definitions.
- `Launcher` - launcher/update wrapper copied into the main output folder.
- `ClickableTransparentOverlay` - overlay library.
- Bundled plugins include `Atlas2`, `AutoHotKeyTrigger`, `Conquerors`, `HealthBars`, `LootValue`, `PickupHelper`, `PlayerBuffBar`, `PreloadAlert`, `Radar` and `RitualWispAlert`. These names are reserved by the updater.

Additional folders such as `Plugins/SamplePluginTemplate` and `Plugins/WorldDrawing` are present in the repository but are not included in the solution build by default.

## Why Rebuild The Whole Solution

A full solution build is required because several projects have Visual Studio/MSBuild copy steps:

- `Launcher` copies `Launcher.exe` and its required DLLs into the main GameHelper output folder.
- Plugin projects copy their DLLs and assets into `GameHelper\bin\<Configuration>\net10.0-windows\win-x64\Plugins\<PluginName>\`.
- `GameHelper` copies repository documentation into the output folder when present.

If you build only `GameHelper`, the application may start without the launcher, plugin DLLs, or plugin assets.

## Refreshing Game Data

After a PoE2 patch, follow the [game data export guide](GameHelper/Data/README.md) to refresh area names, monster categories, stats and animations from the installed game and review Atlas changes.

## Creating A Release

When asked to "create a new release with version vX.Y.Z", use this procedure:

1. Find the latest semantic-version release tag and review every commit after
   it with `git log <latest-tag>..HEAD`.
2. Add a dated `X.Y.Z` section to [`CHANGELOG.md`](CHANGELOG.md) that summarizes
   those commits.
3. Update `Version`, `AssemblyVersion`, and `FileVersion` in
   [`GameHelper/GameHelper.csproj`](GameHelper/GameHelper.csproj). Use `X.Y.Z`
   for `Version` and `X.Y.Z.0` for the assembly and file versions.
4. Build the whole solution in Release mode and resolve any compilation errors.
5. Commit the changelog, project version, and any release-procedure documentation
   as a release commit named `Bump to X.Y.Z`. Do not include unrelated working-tree
   changes.
6. Tag the release commit with `vX.Y.Z`, then force-update the local `latest` tag
   to point to the same commit.
7. Run `create_release.bat vX.Y.Z` from the repository root. Confirm that it
   creates `GameHelper2_vX.Y.Z.zip`, `GameHelper2_vX.Y.Z.manifest.json` and
   `GameHelper2_vX.Y.Z.manifest.sig`. Verify the archive contains a top-level
   `GameHelper` folder.

Creating the commit and tags is local only; pushing the commit, tags, or release
artifact requires a separate explicit request.

## Runtime Configuration

Runtime settings are generated next to the executable when the program runs:

```text
configs\core_settings.json
configs\plugins.json
Plugins\<PluginName>\config\
```

These files are local runtime data and are ignored by Git.

## Troubleshooting

`The current .NET SDK does not support targeting .NET 10.0`

Install the [.NET 10 SDK for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), update Visual Studio, restart Visual Studio, and reopen [`GameOverlay.sln`](GameOverlay.sln).

`NuGet packages did not restore`

Use `Solution Explorer > right-click GameOverlay > Restore NuGet Packages`. Also check `Tools > NuGet Package Manager > Package Manager Settings > Package Sources` and make sure `nuget.org` is enabled.

`Build succeeded, but plugins are missing`

Use `Build > Rebuild Solution`, not `Build Project`. Then check the `Plugins` folder under the `GameHelper` output directory.

`Launcher says GameHelper.exe was not found`

You probably started the launcher from the wrong folder. Open `GameHelper\bin\<Configuration>\net10.0-windows\win-x64\` and run the `Launcher.exe` located there.

`Overlay does not attach to the game`

Run GameHelper with the same privilege level as the game. If the game is elevated, run GameHelper as administrator.

## Useful Official Links

- [Visual Studio downloads](https://visualstudio.microsoft.com/downloads/)
- [Install Visual Studio and choose workloads](https://learn.microsoft.com/en-us/visualstudio/install/install-visual-studio?view=visualstudio)
- [.NET desktop development workload](https://learn.microsoft.com/en-us/visualstudio/install/workload-component-id-vs-community?view=visualstudio)
- [.NET 10 SDK downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
