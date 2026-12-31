"""Fails when a relative link of a Markdown file, or a docs/ path named anywhere in the repository, leads nowhere."""
import os, re, subprocess, sys, urllib.parse

os.chdir(subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip())
files = [f for f in subprocess.check_output(["git", "ls-files", "-z"]).decode().split("\0") if f]
LINK = re.compile(r"\]\(<?([^)>\s]+)>?(?:\s+\"[^\"]*\")?\)|^\[[^\]]+\]:\s+(\S+)", re.M)
# a path as the text writes it; a link to another repository has its own docs folder
NAMED = re.compile(r"(?:https?://\S*?/|(?<![\w./-]))docs/[\w./%-]*")
OURS = "github.com/1stc1t1z3n/pallasite/"
GENERATED = re.compile(r"docs/guide/(commands|packets)/(?!index\.md)")
broken = []


# folders and files made later (by an agent or a build) and a branch name
LATER = ("docs/ops", "docs/site/build", "docs/project/sprints", "docs/drop-tables-2", "docs/reorganise")


def there(path):
    return os.path.exists(path) or GENERATED.match(path) is not None or path.startswith(LATER)


for f in files:
    try:
        text = open(f, encoding="utf-8").read()
    except UnicodeDecodeError:
        continue
    if f.endswith(".md"):
        for a, b in LINK.findall(re.sub(r"^```.*?^```|`[^`\n]*`", "", text, flags=re.M | re.S)):
            link = urllib.parse.unquote((a or b).partition("#")[0])
            if link and not re.match(r"[a-z][a-z0-9+.-]*:|/", link):
                path = os.path.normpath(os.path.join(os.path.dirname(f), link)).replace("\\", "/")
                if not there(path):
                    broken.append(f"{f}: link {link}")
    for match in NAMED.finditer(text):
        found = match.group()
        if re.match(r"[<*{$]", text[match.end():match.end() + 1]) or "NNN" in found or "YYYY" in found:
            continue  # a pattern, not a path
        if found.startswith("http") and OURS not in found:
            continue
        path = urllib.parse.unquote(found[found.index("docs/", found.find(OURS) + 1):]).rstrip(".")
        # docs/... is a branch name
        if path not in ("docs/", "docs/...") and not there(path.rstrip("/")):
            broken.append(f"{f}: names {path}")

print("\n".join(sorted(set(broken))))
sys.exit(f"{len(set(broken))} broken" if broken else 0)
