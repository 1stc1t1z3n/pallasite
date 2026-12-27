#!/usr/bin/env python3
"""Writes THIRD-PARTY-NOTICES.txt of a published server from what its deps.json says is in it.

Usage: third-party-notices.py <published folder>
The texts come from the packages in the NuGet cache (NUGET_PACKAGES or ~/.nuget/packages) and from
.github/release/licenses. A package whose licence is not known here stops the packaging: look at the licence and,
if it may ship, add it to the tables below.
"""
import json
import os
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

LICENSES = pathlib.Path(__file__).resolve().parent.parent / "release" / "licenses"
MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
"""
# licences a package may name (the full text of each is at the end of the notices)
EXPRESSIONS = {"MIT", "Apache-2.0", "PostgreSQL"}
# old packages that give only an address
URLS = {
    "http://www.apache.org/licenses/LICENSE-2.0": "Apache-2.0",
    "https://github.com/zivillian/lzo.net/blob/master/LICENSE": "MIT",
}
# packages whose licence is a file of their own: each was read before it was listed here
FILES = {"CommandLineParser": "MIT", "SQLite": "Public domain"}


def read(path):
    return path.read_text(encoding="utf-8-sig", errors="replace").replace("\r\n", "\n").strip()


def metadata(folder):
    nuspec = next(folder.glob("*.nuspec"))
    root = ET.parse(nuspec).getroot()
    return {e.tag.split("}")[-1]: e for e in root[0]}


def main(stage):
    stage = pathlib.Path(stage)
    cache = pathlib.Path(os.environ.get("NUGET_PACKAGES") or pathlib.Path.home() / ".nuget" / "packages")
    deps = json.loads(read(next(stage.glob("*.deps.json"))))
    out = ["THIRD-PARTY NOTICES", "",
           "Pallasite itself is under the Mozilla Public License 2.0 (file LICENSE). This download also carries the",
           "works below, each under its own licence.", ""]
    used, unknown = set(), []
    for key, library in sorted(deps["libraries"].items(), key=lambda i: i[0].lower()):
        if library["type"] in ("project", "reference"):  # our own
            continue
        name, version = key.split("/")
        name = name.removeprefix("runtimepack.")
        folder = cache / name.lower() / version.lower()
        meta = metadata(folder)
        declared = meta.get("license")
        url = meta.get("licenseUrl")
        licence = None
        if declared is not None and declared.get("type") == "expression":
            licence = declared.text if declared.text in EXPRESSIONS else None
        elif declared is not None:
            licence = FILES.get(name)
        elif url is not None:
            licence = URLS.get(url.text)
        if licence is None:
            unknown.append(f"{name} {version}")
            continue
        used.add(licence)
        out += ["=" * 100, f"{name} {version}", f"Licence: {licence}"]
        for tag, label in (("copyright", "Copyright"), ("authors", "Authors"), ("projectUrl", "Project")):
            if tag in meta and meta[tag].text:
                out.append(f"{label}: {meta[tag].text.strip()}")
        # the package's own licence and notices, the .NET runtime's included
        for file in sorted(folder.iterdir()):
            if file.is_file() and re.match(r"(?i)(licen[sc]e|notice|copying|third-party-notices)", file.name):
                out += ["", f"--- {file.name} ---", "", read(file)]
        out.append("")
    if unknown:
        sys.exit("::error::no known licence for: " + ", ".join(unknown))
    for licence in sorted(used & EXPRESSIONS):
        text = MIT if licence == "MIT" else read(LICENSES / f"{licence}.txt")
        out += ["=" * 100, f"The {licence} licence", "", text.strip(), ""]
    (stage / "THIRD-PARTY-NOTICES.txt").write_text("\n".join(out), encoding="utf-8")


if __name__ == "__main__":
    main(sys.argv[1])
