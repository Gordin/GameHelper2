# Plugin template

A minimal GameHelper plugin, ready to be installed and updated from GitHub through
**Settings → Plugins**.

## 1. Create your plugin

1. Copy the `Changeme` folder to `Plugins/<YourName>` (directly under `Plugins/`, so the
   `..\..\GameHelper` paths in the `.csproj` resolve).
2. Rename `Changeme` everywhere: the folder, `Changeme.csproj`, the namespace and the
   `ChangemeCore` / `ChangemeSettings` classes. The DLL name must match the folder name, or
   GameHelper will not find the plugin.
3. Build the solution. The plugin is staged into
   `GameHelper/bin/<Config>/net10.0-windows/win-x64/Plugins/<YourName>/`.

## 2. Fill in `plugin.json`

`plugin.json` sits next to the `.csproj` (that folder is usually the root of your plugin's
repository). It is copied next to your DLL on every build.

```json
{
  "name": "YourName",
  "version": "1.0.0",
  "description": "What this plugin does, in one line.",
  "author": "Your Name",
  "repository": "https://github.com/your-name/YourName",
  "gameHelper": {
    "min": "3.0.8",
    "max": "3.0.*"
  }
}
```

| Field | Meaning |
|---|---|
| `name` | Required. Same as the folder / DLL name. |
| `version` | Your plugin's version. Shown in the plugin list and used to name the release archive. |
| `description` | Optional, one line. |
| `author` | Optional, exactly one name (a string). Shown in the plugin list as "by <author>"; without it GameHelper falls back to the owner of the `repository` URL. |
| `repository` | Your GitHub repository. With it, GameHelper checks your releases for updates even when the user installed the plugin by hand. |
| `gameHelper.min` | Lowest GameHelper version the plugin works with (inclusive). Leave it as `""` and the first build fills in the version you build against. |
| `gameHelper.max` | Optional highest version (inclusive). The last part may be `*`: `3.0.*` means any 3.0.x. Leave it out unless you know a newer GameHelper breaks the plugin. |
| `conflicts` | Optional list of plugin folder names that cannot be enabled together with this one (case-insensitive). Enabling this plugin disables the listed ones, and the plugin list shows a warning. Declaring it on one side is enough. |

All fields except `name` are optional. A plugin without `plugin.json`, or without a
`gameHelper` range, is treated as compatible with every GameHelper version. A plugin outside
its declared range is only **marked** in the plugin list, never blocked.

## 3. Publish a release

1. Raise `version` in `plugin.json`.
2. Build the release archive:

   ```powershell
   dotnet build -c Release -t:PackPlugin
   ```

   This writes `bin/<YourName>-<version>.zip`, laid out as `<YourName>/<YourName>.dll` plus
   `plugin.json`, `Localization/` and anything else your build stages. It is exactly what the
   plugin manager installs.
3. Commit, then create a GitHub release whose **tag is the version** (for example `v1.0.0`) and
   attach the zip to it. GameHelper offers an update whenever your latest release has a tag the
   user has not installed yet.

GitHub adds "Source code (zip)" and "Source code (tar.gz)" to every release; GameHelper ignores
them and installs the archive you attached (`.zip`, `.7z`, `.rar`, `.tar.gz`, `.tgz` or `.tar`).

## 4. What users see

In **Settings → Plugins** users add your repository with **Add from GitHub** (or it is picked up
from `repository` in `plugin.json`), then use **Check** / **Install** / **Update**. Updating
unloads the old version, replaces its files (the plugin's `config/` folder is kept) and loads the
new one without restarting GameHelper. If the old files are still in use, the update is applied
on the next start.
