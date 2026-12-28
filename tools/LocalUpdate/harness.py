"""Loopback-only release fixture for disposable Windows GameHelper builds."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import tempfile
import threading
import time
import zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

TOOLS = Path(__file__).resolve().parents[1]
ROOT = TOOLS.parent
SCENARIOS = ["Valid", "CorruptZip", "InvalidSignature", "WrongSigningKey",
             "MissingSignature", "ModifiedManifest", "Offline", "OlderRelease"]


def run(*command, cwd=ROOT):
    subprocess.run(command, cwd=cwd, check=True)


def prepare(work, port):
    source = work / "source"
    # Exclude machine-local solution additions, build output, secrets and runtime settings.
    tracked = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode().split("\0")
    for name in tracked:
        if not name or not (ROOT / name).is_file() or name.startswith("tools/"):
            continue
        target = source / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / name, target)
    (source / "GameOverlay.sln").write_bytes(subprocess.check_output(
        ["git", "show", "HEAD:GameOverlay.sln"], cwd=ROOT))
    gh = source / "GameHelper"
    for file in [*(ROOT / "GameHelper/Updates").glob("*.cs"),
                 ROOT / "GameHelper/Settings/SettingsWindow.Updates.cs"]:
        target = source / file.relative_to(ROOT)
        target.parent.mkdir(exist_ok=True)
        shutil.copyfile(file, target)
    shutil.copyfile(TOOLS / "LocalUpdate/LocalTest.cs", gh / "LocalTest.cs")
    (gh / "LocalTestServer.cs").write_text(
        f'namespace GameHelper.Updates; internal static class LocalTestServer {{ public const string Url = "http://127.0.0.1:{port}"; }}')
    for folder in (gh, source / "Launcher"):
        manifest = folder / "app.manifest"
        manifest.write_text(manifest.read_text(encoding="utf-8-sig").replace("requireAdministrator", "asInvoker"), encoding="utf-8")

    keylist = gh / "Updates/ReleaseKeys.txt"
    keylist.write_text("")
    password = work / "pass"
    password.write_text(secrets.token_hex(32))

    def sign(key, keys, *args):
        run("pwsh", "-NoProfile", "-File", TOOLS / "Sign-GameHelperRelease.ps1",
            "-KeyPath", work / key, "-PublicKeys", keys, "-PasswordFile", password, *args)

    sign("test.pem", keylist, "-Initialize")
    project = gh / "GameHelper.csproj"
    template = project.read_text(encoding="utf-8-sig").replace(
        "<TargetFramework>", "<DefineConstants>$(DefineConstants);LOCAL_UPDATE_TEST</DefineConstants>\n    <TargetFramework>")
    old = re.search(r"<Version>([0-9.]+)</Version>", template)[1]
    major, minor, patch = old.split(".")
    new = f"{major}.{minor}.{int(patch)+1}"
    output = gh / "bin/Release/net10.0-windows/win-x64"
    for version in (old, new):
        project.write_text(template.replace(f">{old}<", f">{version}<").replace(f">{old}.0<", f">{version}.0<"), encoding="utf-8")
        run("dotnet", "build", "GameOverlay.sln", "-c", "Release", "-clp:ErrorsOnly", cwd=source)
        if version == old:
            shutil.copytree(output, work / "Installed")
    package = work / f"GameHelper2_v{new}.zip"
    with zipfile.ZipFile(package, "w", zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
        for path in sorted(output.rglob("*")):
            if path.is_file():
                archive.write(path, "GameHelper/" + path.relative_to(output).as_posix())
    sign("wrong.pem", work / "wrong.keys", "-Initialize")
    sign("wrong.pem", work / "wrong.keys", "-Zip", package)
    wrong = package.with_suffix(".manifest.sig").read_bytes()
    sign("test.pem", keylist, "-Zip", package, "-BuiltAssembly", output / "GameHelper.dll")
    for name in ("pass", "wrong.pem", "test.pem"):
        (work / name).unlink()
    return old, new, package, wrong


def flip(data):
    return bytes([data[0] ^ 1]) + data[1:]


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        server = self.server
        server.requests.append(self.path)
        if server.scenario == "Offline":
            return self.send_error(503)
        if self.path in ("/repos/Gordin/GameHelper2/releases/latest",
                         f"/repos/Gordin/GameHelper2/releases/tags/v{server.version}"):
            assets = [{"name": name, "size": len(data), "digest": "sha256:" + server.digest}
                      for name, data in server.assets.items()]
            tag = "0.0.1" if server.scenario == "OlderRelease" else server.version
            if tag != server.version:
                assets[0]["name"] = f"GameHelper2_v{tag}.zip"
            body = json.dumps(dict(tag_name="v"+tag, draft=False, prerelease=False, assets=assets)).encode()
        else:
            prefix = f"/Gordin/GameHelper2/releases/download/v{server.version}/"
            if not self.path.startswith(prefix) or self.path[len(prefix):] not in server.assets:
                return self.send_error(404)
            body = server.assets[self.path[len(prefix):]]
        self.send_response(200)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def configure(server, scenario):
    server.scenario = scenario
    server.requests = []
    package = server.package
    sig = package.with_suffix(".manifest.sig")
    manifest = package.with_suffix(".manifest.json")
    server.assets = {file.name: file.read_bytes() for file in (package, sig, manifest)}
    if scenario == "WrongSigningKey":
        server.assets[sig.name] = server.wrong
    elif scenario == "MissingSignature":
        del server.assets[sig.name]
    elif scenario in ("CorruptZip", "InvalidSignature", "ModifiedManifest"):
        name = {"CorruptZip": package, "InvalidSignature": sig, "ModifiedManifest": manifest}[scenario].name
        server.assets[name] = flip(server.assets[name])


def automated(server, install):
    if not __debug__:
        raise RuntimeError("Run Python without optimization so test assertions are enabled.")
    pending = install / "Updates" / server.package.name
    pending.parent.mkdir(exist_ok=True)
    settings = install / "Plugins/Radar/config/test.txt"
    settings.parent.mkdir(parents=True, exist_ok=True)
    settings.write_text("unchanged")
    original = (install / "GameHelper.dll").read_bytes()

    def launch(command, notice="None", version=None):
        result = install / "test-result"
        result.unlink(missing_ok=True)
        (install / "test-command").write_text(command)
        subprocess.run([install / "GameHelper.exe"], cwd=install, check=True, timeout=60)
        deadline = time.monotonic() + 60
        while not result.exists() and time.monotonic() < deadline:
            time.sleep(.1)
        if not result.exists():
            raise RuntimeError(f"No restart result for {command}. Inspect {install}")
        lines = result.read_text(encoding="utf-8-sig").splitlines()
        assert lines[:2] == [version or server.old, notice], (command, lines)
        assert settings.read_text() == "unchanged"
        print("PASS", server.scenario, command, *lines[:3], flush=True)
        return lines

    for scenario in SCENARIOS[1:]:
        configure(server, scenario)
        status = launch("download")
        assert not pending.exists() and not status[3]
        assert any("latest" in path for path in server.requests)
        if scenario != "CorruptZip":
            assert not any(path.endswith(".zip") for path in server.requests)
        pending.write_bytes(server.assets[server.package.name])
        expected = {"CorruptZip": "Invalid", "Offline": "Offline", "OlderRelease": "Invalid"}
        launch("startup", expected.get(scenario, "Signature"))
        assert pending.exists() and (install / "GameHelper.dll").read_bytes() == original
        pending.unlink()

    configure(server, "Valid")
    assert launch("auto")[3].lower() == server.digest
    pending.unlink()
    count = len(server.requests)
    launch("auto")
    assert len(server.requests) == count and not pending.exists()
    assert launch("download")[3].lower() == server.digest
    pending.write_bytes(flip(pending.read_bytes()))
    launch("startup", "Invalid")
    pending.write_bytes(server.package.read_bytes())
    # A Windows handle without delete sharing prevents replacement midway through the install.
    with (install / "Launcher.dll").open("rb"):
        launch("startup", "Failed")
    assert (install / "GameHelper.dll").read_bytes() == original
    assert launch("startup", "Installed", server.version)[4] == "True"
    assert not pending.exists()
    assert launch("restore", "Restored")[4] == "False"
    assert (install / "GameHelper.dll").read_bytes() == original
    launch("restart-now", "Installed", server.version)
    assert not pending.exists()
    assert launch("clear", version=server.version)[4] == "False"
    print("All local update scenarios passed.")


def interactive(install):
    # Restarted overlays use a randomized launcher filename. Check the directory rather
    # than tracking only the original process, and never close the user's other sessions.
    command = """
        $root = [IO.Path]::GetFullPath((Get-Location).Path) + '\\'
        foreach ($process in Get-Process) {
            if ($process.Path -and $process.Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
                exit 1
            }
        }
    """
    print("Use Settings > Updates. After downloading, click Restart now or exit and press Enter here.")
    print("After exiting GameHelper, type q to stop and clean up.")
    subprocess.Popen([install / "GameHelper.exe"], cwd=install)
    while True:
        choice = input("Enter to launch again or q to finish: ").strip().lower()
        if subprocess.run(["pwsh", "-NoProfile", "-Command", command], cwd=install).returncode:
            print("Close the test instance and wait for any update in progress to finish first.")
            continue
        if choice == "q":
            return
        subprocess.Popen([install / "GameHelper.exe"], cwd=install)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--automated", action="store_true")
    parser.add_argument("--scenario", choices=SCENARIOS, default="Valid")
    args = parser.parse_args()
    work = Path(tempfile.mkdtemp(prefix="gh-local-"))
    print("Disposable test folder", work, flush=True)
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        server.old, server.version, server.package, server.wrong = prepare(work, server.server_port)
        server.digest = hashlib.sha256(server.package.read_bytes()).hexdigest()
        configure(server, args.scenario)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        install = work / "Installed"
        try:
            if args.automated:
                automated(server, install)
            else:
                print(f"LOCAL UPDATE TEST {server.old} -> {server.version} ({args.scenario})")
                interactive(install)
        finally:
            server.shutdown()
    # Only the unique directory allocated above is removed. Preserve failed runs for diagnosis.
    for attempt in range(20):
        try:
            shutil.rmtree(work)
            return
        except PermissionError:
            time.sleep(.25)
    raise RuntimeError(f"Close the test installation before removing {work}")


if __name__ == "__main__":
    main()
