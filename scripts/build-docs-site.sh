#!/usr/bin/env bash
# Builds the static documentation site into one folder that can be served from any path:
#
#   index.html                    redirects to docs/
#   docs/                         the docs/ site, with docs/*.md pages rendered to HTML
#   assets/branding/              logos and icons the site links to
#   api/                          XML API documentation from a build of the solution
#
#   scripts/build-docs-site.sh [--output DIR] [--configuration Release] [--skip-api]
#
# Needs Node.js (npx) to render Markdown. Build first for the API documentation:
#   dotnet build PlasmaBuild.CrossPlatform.slnf --configuration Release
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
output="$root/artifacts/docs-site"
configuration="Release"
include_api=1
marked="marked@12.0.2"

while [ $# -gt 0 ]; do
    case "$1" in
        --output) output="$2"; shift 2 ;;
        --configuration) configuration="$2"; shift 2 ;;
        --skip-api) include_api=0; shift ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

rm -rf "$output"
mkdir -p "$output/docs" "$output/assets/branding"
cp "$root/docs/app.js" "$root/docs/styles.css" "$output/docs/"

# The site shows the product version from Directory.Build.props (VersionPrefix and VersionSuffix), so the page never
# carries a version of its own.
version_prefix="$(sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' "$root/Directory.Build.props" | head -n 1)"
version_suffix="$(sed -n 's:.*<VersionSuffix>\(.*\)</VersionSuffix>.*:\1:p' "$root/Directory.Build.props" | head -n 1)"
if [ -z "$version_prefix" ]; then
    echo "No VersionPrefix was found in Directory.Build.props." >&2
    exit 1
fi
version="$version_prefix${version_suffix:+-$version_suffix}"
sed "s:<span class=\"version\" data-plasmabuild-version>[^<]*</span>:<span class=\"version\" data-plasmabuild-version>$version</span>:" \
    "$root/docs/index.html" > "$output/docs/index.html"
grep -q "data-plasmabuild-version>$version<" "$output/docs/index.html" || {
    echo "docs/index.html has no <span class=\"version\" data-plasmabuild-version> element to stamp." >&2
    exit 1
}
echo "Documentation version $version"
cp "$root"/assets/branding/*.png "$root"/assets/branding/*.svg "$output/assets/branding/"

cat > "$output/index.html" <<'HTML'
<!doctype html>
<html lang="en">
<head>
    <meta charset="utf-8">
    <meta http-equiv="refresh" content="0; url=docs/">
    <title>PlasmaBuild Documentation</title>
</head>
<body>
    <p><a href="docs/">PlasmaBuild documentation</a></p>
</body>
</html>
HTML

# Renders docs/<name>.md to docs/<name>.html with the site's styles.
render_page() {
    local markdown="$1"
    local name title body
    name="$(basename "$markdown" .md)"
    title="$(sed -n 's/^# //p' "$markdown" | head -n 1)"
    body="$(npx --yes "$marked" --gfm -i "$markdown")"
    {
        cat <<HTML
<!doctype html>
<html lang="en" data-theme="dark">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <meta name="theme-color" content="#07111B">
    <title>${title:-$name} - PlasmaBuild Documentation</title>
    <link rel="icon" href="../assets/branding/plasmabuild-icon-32.png" sizes="32x32">
    <link rel="stylesheet" href="styles.css">
    <style>
        .page { max-width: 880px; margin: 0 auto; padding: 48px 28px 80px; }
        .page h1 { font-size: clamp(36px, 5vw, 56px); }
        .page h2 { margin-top: 48px; font-size: clamp(24px, 3vw, 32px); }
        .page table { width: 100%; border-collapse: collapse; margin: 22px 0; font-size: 14px; }
        .page th, .page td { padding: 8px 10px; border-bottom: 1px solid var(--line); text-align: left; vertical-align: top; }
        .page a { color: var(--ember-bright); }
        .back { color: var(--text-soft); font-size: 13px; text-decoration: none; }
    </style>
    <script>
        try {
            const theme = localStorage.getItem('plasmabuild-docs-theme');
            if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme;
        } catch { }
    </script>
</head>
<body>
    <main class="page">
        <a class="back" href="index.html">&larr; PlasmaBuild documentation</a>
HTML
        printf '%s\n' "$body"
        cat <<'HTML'
    </main>
</body>
</html>
HTML
    } > "$output/docs/$name.html"
    echo "Rendered docs/$name.html"
}

for markdown in "$root"/docs/*.md; do
    [ -e "$markdown" ] || continue
    render_page "$markdown"
done

if [ "$include_api" = 1 ]; then
    mkdir -p "$output/api"
    # The XML documentation of PlasmaBuild's own assemblies; bin folders also hold package documentation.
    while IFS= read -r xml; do
        cp "$xml" "$output/api/$(basename "$xml")"
    done < <(find "$root/src" -path "*/bin/$configuration/*" -iname 'plasmabuild*.xml' | sort)

    if ! ls "$output"/api/*.xml >/dev/null 2>&1; then
        echo "No XML API documentation was found under src/*/bin/$configuration; build the solution first or pass --skip-api." >&2
        exit 1
    fi

    {
        echo '<!doctype html><html lang="en"><head><meta charset="utf-8"><title>PlasmaBuild API documentation</title></head><body>'
        echo '<h1>PlasmaBuild API documentation</h1><p>XML documentation generated by the compiler, one file per assembly.</p><ul>'
        for xml in "$output"/api/*.xml; do
            file="$(basename "$xml")"
            echo "<li><a href=\"$file\">$file</a></li>"
        done
        echo '</ul><p><a href="../docs/">PlasmaBuild documentation</a></p></body></html>'
    } > "$output/api/index.html"
    echo "Copied $(ls "$output"/api/*.xml | wc -l | tr -d ' ') XML API documentation files"
fi

echo "$output"
