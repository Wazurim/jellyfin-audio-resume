"""Build installer ZIPs and merge their verified entries into a Jellyfin catalog."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import zipfile


PLUGIN_ID = "d923cf14-2280-4fc1-a703-450b942af309"
DLL = "Jellyfin.Plugin.AudioResume.dll"
LICENSE = Path(__file__).resolve().parent.parent / "LICENSE"
RELEASE_ABIS = {"10.11.0.0", "12.0.0.0"}


def version_key(value):
    if not re.fullmatch(r"(?:0|[1-9]\d*)(?:\.(?:0|[1-9]\d*)){3}", value):
        raise ValueError(f"Expected a four-part Jellyfin version, got {value!r}")
    return tuple(map(int, value.split(".")))


def checksum(path):
    with path.open("rb") as package:
        # Jellyfin's installer uses MD5 to verify downloaded ZIP bytes.
        return hashlib.file_digest(package, lambda: hashlib.md5(usedforsecurity=False)).hexdigest()


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def package(dll_path, output, jellyfin, version, repository, changelog):
    abi = jellyfin + ".0"
    plugin_version = version_key(version)
    abi_version = version_key(abi)
    if abi not in RELEASE_ABIS or plugin_version[-1] != int(abi_version[0] == 12):
        raise ValueError("The package version does not match a supported release ABI.")
    if not re.fullmatch(r"[\w.-]+/[\w.-]+", repository):
        raise ValueError("Expected a GitHub owner/repository.")
    binary = dll_path.read_bytes()
    if not binary.startswith(b"MZ"):
        raise ValueError(f"{dll_path} does not contain a Windows PE/.NET assembly.")

    output.mkdir(parents=True, exist_ok=True)
    asset = f"AudioResume-jf{jellyfin}.zip"
    archive = output / asset
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED) as bundle:
        # A fixed ZIP timestamp makes the same build safe to retry.
        bundle.writestr(zipfile.ZipInfo(DLL), binary, compress_type=zipfile.ZIP_DEFLATED)
        bundle.writestr(zipfile.ZipInfo(LICENSE.name), LICENSE.read_bytes(), compress_type=zipfile.ZIP_DEFLATED)

    release_tag = "v" + ".".join(version.split(".")[:3])
    entry = {
        "version": version,
        "targetAbi": abi,
        "sourceUrl": f"https://github.com/{repository}/releases/download/{release_tag}/{asset}",
        "checksum": checksum(archive),
        "timestamp": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "changelog": changelog,
    }
    write_json(output / f"{asset}.json", entry)


def merge(path, output, artifact_directory, repository):
    packages = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(packages, list):
        raise ValueError("The catalog must contain an array of packages.")
    matches = [package for package in packages if package.get("guid") == PLUGIN_ID]
    if len(matches) > 1:
        raise ValueError("Duplicate Audio Resume packages in the catalog.")
    if matches:
        plugin = matches[0]
    else:
        plugin = {
            "guid": PLUGIN_ID,
            "name": "Audio Resume",
            "description": "Server-side listening positions for long audio tracks in selected libraries.",
            "overview": "Resume long audio tracks",
            "owner": repository.split("/")[0],
            "category": "General",
            "versions": [],
        }
        packages.append(plugin)

    existing = {entry["version"]: entry for entry in plugin["versions"]}
    if len(existing) != len(plugin["versions"]):
        raise ValueError("Duplicate Audio Resume versions in the catalog.")
    for entry in existing.values():
        validate_entry(entry, repository)

    entries = []
    for metadata in sorted(artifact_directory.rglob("AudioResume-*.zip.json")):
        entry = json.loads(metadata.read_text(encoding="utf-8"))
        validate_entry(entry, repository)
        archive = metadata.with_suffix("")
        if entry["sourceUrl"].rsplit("/", 1)[-1] != archive.name or checksum(archive) != entry["checksum"]:
            raise ValueError(f"Checksum or asset filename mismatch for {archive}")
        with zipfile.ZipFile(archive) as bundle:
            if bundle.namelist() != [DLL, LICENSE.name] or bundle.testzip() is not None or not bundle.read(DLL).startswith(b"MZ"):
                raise ValueError(f"Invalid plugin ZIP layout or DLL in {archive}")
        entries.append(entry)

    if len(entries) != len(RELEASE_ABIS) or {entry["targetAbi"] for entry in entries} != RELEASE_ABIS:
        raise ValueError("A release requires one verified archive for each configured ABI.")
    if len({version_key(entry["version"])[:3] for entry in entries}) != 1:
        raise ValueError("All archives in a release must use the same plugin version prefix.")

    for entry in entries:
        version = entry["version"]
        previous = existing.get(version)
        if previous is not None:
            if any(previous[field] != entry[field] for field in ("targetAbi", "sourceUrl", "checksum")):
                raise ValueError(f"Published plugin version {version} must stay immutable.")
        else:
            existing[version] = entry
    plugin["versions"] = sorted(existing.values(), key=lambda entry: version_key(entry["version"]), reverse=True)
    write_json(output, packages)


def validate_entry(entry, repository):
    version = version_key(entry["version"])
    abi = entry["targetAbi"]
    abi_parts = version_key(abi)
    if abi not in RELEASE_ABIS or version[-1] != int(abi_parts[0] == 12):
        raise ValueError(f"Version {entry['version']} and target ABI {abi} do not match.")
    tag = "v" + ".".join(map(str, version[:3]))
    asset = "AudioResume-jf" + ".".join(map(str, abi_parts[:3])) + ".zip"
    if entry["sourceUrl"] != f"https://github.com/{repository}/releases/download/{tag}/{asset}":
        raise ValueError("Plugin sourceUrl does not match its release and ABI.")
    if not re.fullmatch(r"[0-9a-f]{32}", entry["checksum"]):
        raise ValueError("Expected a Jellyfin MD5 checksum.")
    if datetime.fromisoformat(entry["timestamp"]).utcoffset() is None:
        raise ValueError("Expected a timestamp with a timezone.")
    if not isinstance(entry["changelog"], str):
        raise ValueError("Expected a changelog string.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    build = commands.add_parser("package")
    build.add_argument("--dll", type=Path, required=True)
    build.add_argument("--output", type=Path, required=True)
    build.add_argument("--jellyfin", required=True)
    build.add_argument("--version", required=True)
    build.add_argument("--repository", required=True)
    build.add_argument("--changelog", required=True)

    catalog = commands.add_parser("merge")
    catalog.add_argument("--manifest", type=Path, required=True)
    catalog.add_argument("--output", type=Path, required=True)
    catalog.add_argument("--artifacts", type=Path, required=True)
    catalog.add_argument("--repository", required=True)
    args = parser.parse_args()
    if args.command == "package":
        package(args.dll, args.output, args.jellyfin, args.version, args.repository, args.changelog)
    else:
        merge(args.manifest, args.output, args.artifacts, args.repository)


if __name__ == "__main__":
    main()
