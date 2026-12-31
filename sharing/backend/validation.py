"""Bounded validation for content accepted by the SGL library."""
import hashlib
import io
import json
import re
import unicodedata
import zipfile
from pathlib import Path

MAX_MAP = 128_000_000
MAX_MODE = 1_048_576


def _mode_variants():
    # Lambda ships the same manifest that SGL.Core embeds. Tests use the source file.
    catalog = Path(__file__).with_name("base-modes.json")
    if not catalog.is_file():
        catalog = Path(__file__).resolve().parents[2] / "src/SGL.Core/Data/base-modes.json"
    bases = json.loads(catalog.read_text(encoding="utf-8-sig"))
    variants = frozenset(base["variant"] for base in bases)
    if not variants or not all(re.fullmatch(r"PortalWarsGameVariant:GV_[A-Za-z0-9_]+", v) for v in variants):
        raise ValueError("Invalid SGL base-mode catalog.")
    return variants


VARIANTS = _mode_variants()


def app_version(value):
    require(isinstance(value, str) and re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){2}", value), "Invalid app version.")
    return value


def crash_report(body, now):
    # No arbitrary messages, paths, chat, user identifiers or general-purpose log fields.
    require(set(body) == {"id", "version", "occurredAt", "source", "code", "log"}, "Invalid report fields.")
    identity(body["id"])
    app_version(body["version"])
    require(type(body["occurredAt"]) is int and now - 7 * 86400 <= body["occurredAt"] <= now + 900, "Invalid report time.")
    require(isinstance(body["code"], str) and re.fullmatch("[A-F0-9]{8}", body["code"]), "Invalid error code.")
    lines = body["log"]
    require(isinstance(lines, list) and 1 <= len(lines) <= 24, "Invalid diagnostic log.")
    if body["source"] == "splitgate":
        pattern = (r"exit|fatal|critical|assertion|access-violation|unhandled|gpu-crash|out-of-memory|"
                   r"(?:LogWindows|LogOutputDevice|LogD3D12RHI|LogRHI|LogMemory|LogCore|LogEngine|LogRenderer|LogStreaming|LogNet|LogLua):(?:Error|Fatal)|"
                   r"(?:PortalWars2-Win64-Shipping\.exe|UE4SS\.dll|KERNELBASE\.dll|ntdll\.dll|D3D12Core\.dll|dxgi\.dll|nvwgf2umx\.dll)")
    else:
        require(body["source"] in ("sgl-fatal", "sgl-startup", "sgl-ui"), "Invalid report source.")
        pattern = r"(?:type:[A-Za-z_]|at:SGL\.)[A-Za-z0-9_.<>+\x60]{1,150}"
    require(all(isinstance(line, str) and re.fullmatch(pattern, line) for line in lines), "Invalid diagnostic entry.")
    return body


def tags(value):
    require(isinstance(value, list) and len(value) <= 20, "Use at most 20 tags.")
    normalized = {}
    for entry in value:
        require(isinstance(entry, str), "Tags must be text.")
        require(not any(unicodedata.category(c) == "Cs" for c in entry), "Tags must contain valid Unicode.")
        label = " ".join(unicodedata.normalize("NFC", entry).split())
        require(0 < len(label.encode("utf-16-le")) // 2 <= 40 and "," not in label and not any(unicodedata.category(c) == "Cc" for c in label), "Use tags of 1–40 characters without commas or control characters.")
        normalized.setdefault(label.casefold(), label)
    return sorted(normalized.values(), key=str.casefold)


class Problem(Exception):
    def __init__(self, status, message):
        super().__init__(message)
        self.status = status


def require(test, message, status=400):
    if not test:
        raise Problem(status, message)


def text(value, name, maximum, empty=False):
    require(isinstance(value, str), f"{name} must be text.")
    value = value.strip()
    multiline = name in ("description", "change note", "creator credits")
    require((empty or value) and len(value) <= maximum and not any(ord(c) < 32 and not (multiline and c in "\r\n\t") for c in value), f"Invalid {name}.")
    return value


def identity(value):
    require(isinstance(value, str) and re.fullmatch(r"[a-f0-9]{32}", value), "Invalid item or revision identity.")
    return value


def digest(data):
    return hashlib.sha256(data).hexdigest()


def json_bytes(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode("utf-8")


def playlist(value):
    """Only the playlist definition travels. Game saves and local paths stay out."""
    require(isinstance(value, dict) and set(value) == {"version", "name", "playlist"}
            and type(value["version"]) is int and value["version"] == 1, "Invalid playlist version.")
    def label(name):
        require(text(name, "playlist name", 120) == name and not name.startswith("PortalWarsGameVariant:"),
                "Invalid playlist name.")
        return name

    def names(entries, minimum, maximum):
        require(isinstance(entries, list) and minimum <= len(entries) <= maximum, "Invalid playlist entries.")
        require(len({label(x).lower() for x in entries}) == len(entries), "Duplicate playlist entry.")
        return set(entries)

    label(value["name"])
    data = value["playlist"]
    require(isinstance(data, dict) and set(data) == {
        "gamemodes", "mapLists", "assignments", "modeReferences", "mapReferences"
    }, "Invalid playlist definition.")
    modes = names(data["gamemodes"], 1, 2048)
    lists, links = data["mapLists"], data["assignments"]
    require(isinstance(lists, dict) and isinstance(links, dict) and set(links) <= modes, "Invalid map lists.")
    pools = names(list(lists), 1, 100)
    maps = set()
    for entries in lists.values():
        maps.update(names(entries, 1, 5000))
    for group in links.values():
        require(names(group, 0, 100) <= pools, "Unknown map list.")
    require(any(links.values()), "Link at least one mode to maps.")
    for field, allowed, key in (("modeReferences", modes, "source"), ("mapReferences", maps, "fileId")):
        refs = data[field]
        require(isinstance(refs, dict) and set(refs) <= allowed, "Unknown playlist reference.")
        for ref in refs.values():
            require(isinstance(ref, dict) and set(ref) == {"name", key}, "Invalid playlist reference.")
            label(ref["name"])
            if key == "source":
                require(ref[key] in ("Official", "Group", "Custom"), "Invalid gamemode source.")
            else:
                require(isinstance(ref[key], str) and len(ref[key]) <= 180 and
                        (not ref[key] or re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_.-]*(?:\([0-9]+\))?", ref[key])),
                        "Invalid map identity.")
    raw = json_bytes(value)
    require(len(raw) <= 512 * 1024, "Playlist exceeds 512 KB.")
    return raw


def mode(payload):
    require(isinstance(payload, dict) and set(payload) == {"Version", "Variant", "Options"}, "Invalid gamemode payload.")
    require(type(payload["Version"]) is int and payload["Version"] == 1 and isinstance(payload["Variant"], str) and payload["Variant"] in VARIANTS, "Unsupported gamemode base.")
    options = payload["Options"]
    require(isinstance(options, dict) and set(options) == {"CustomName", "OptionMap"}, "Invalid gamemode options.")
    text(options["CustomName"], "gamemode name", 80)
    contexts = options["OptionMap"]
    require(isinstance(contexts, dict) and 1 <= len(contexts) <= 32, "Invalid option contexts.")
    for key, context in contexts.items():
        require(re.fullmatch(r"[a-fA-F0-9]{32}", key) and isinstance(context, dict) and set(context) <= {"Options", "InheritsFrom"}, "Invalid option context.")
        require("InheritsFrom" not in context or context["InheritsFrom"] in contexts, "Invalid inherited context.")
        values = context.get("Options")
        require(isinstance(values, dict) and len(values) <= 128 and all(k.startswith("/Script/") for k in values), "Invalid option types.")
    data = json_bytes(payload)
    require(len(data) <= MAX_MODE, "Gamemode exceeds 1 MB.")
    return data


def map_archive(data):
    require(4 <= len(data) <= MAX_MAP and data[:2] == b"PK", "Expected a map .bin ZIP archive.")
    try:
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            entries = archive.infolist()
            require(len(entries) <= 1024 and sum(e.file_size for e in entries) <= 1_000_000_000, "Map expansion limit exceeded.")
            names = set()
            for entry in entries:
                parts = entry.filename.split("/")
                require(not entry.filename.startswith("/") and "\\" not in entry.filename and not any(p in (".", "..") or ":" in p for p in parts), "Unsafe map entry.")
                require(entry.filename.lower() not in names, "Duplicate map entry.")
                names.add(entry.filename.lower())
            require("World.cf1047" in archive.namelist() and archive.getinfo("World.cf1047").file_size > 0, "Archive contains no map data. Prefabs are not supported.")
            # Stream the world to check decompression and CRC without retaining it.
            with archive.open("World.cf1047") as world:
                while world.read(65_536):
                    pass
            metadata = {}
            if "info.json" in archive.namelist():
                require(archive.getinfo("info.json").file_size <= 65_536, "Map metadata exceeds 64 KB.")
                metadata = json.loads(archive.read("info.json").decode("utf-8-sig"))
                require(isinstance(metadata, dict), "Invalid map metadata.")
            preview = None
            if "Screenshot.jpg" in archive.namelist() and archive.getinfo("Screenshot.jpg").file_size <= 2_000_000:
                image = archive.read("Screenshot.jpg")
                if image.startswith(b"\xff\xd8\xff"):
                    preview = image
            return metadata, preview
    except (zipfile.BadZipFile, UnicodeError, json.JSONDecodeError, RuntimeError, EOFError, NotImplementedError) as error:
        raise Problem(400, "Invalid or damaged map archive.") from error
