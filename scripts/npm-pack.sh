#!/usr/bin/env bash
# Builds the npm packages of one pushed commit: the k-lani-bot launcher and one binary package per published platform.
# The binaries come from a clean export of that commit, carry no debug symbols or local paths, and are scanned for private
# traces before packing. This script publishes nothing; .github/workflows/npm-publish.yml
# runs it for a GitHub release and uploads the result.
#
#   scripts/npm-pack.sh <npm-version> <commit>      for example: scripts/npm-pack.sh 0.2610.609-alpha.3 $(git rev-parse HEAD)
set -euo pipefail
umask 022
ulimit -c 0
repo_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
npm_version=${1:?Supply the npm version, for example 0.2610.609-alpha.3}
source_commit=${2:?Supply the exact commit to package}
[[ "$source_commit" =~ ^[0-9a-f]{40}$ ]] || { printf 'An exact 40-character commit hash is required.\n' >&2; exit 2; }
# npm compares versions as SemVer 2.0.0: numeric parts without leading zeros, so 0.2610.0609 is written 0.2610.609.
[[ "$npm_version" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?$ ]] \
    || { printf 'The npm version must be SemVer without leading zeros, for example 0.2610.609-alpha.3.\n' >&2; exit 2; }
output="$repo_root/.artifacts/npm/$npm_version"
[[ ! -e "$output" ]] || { printf 'Packages for %s already exist; a published version can never be reused.\n' "$npm_version" >&2; exit 2; }

work=$(mktemp -d "${TMPDIR:-/tmp}/k-lani-bot-npm.XXXXXXXX")
trap 'find "$work" -depth -delete' EXIT
source_tree="$work/source"
mkdir -p "$source_tree" "$output"
git -C "$repo_root" archive "$source_commit" | tar -xf - -C "$source_tree"
cd "$source_tree"
review_project="$source_tree/tools/k-lani-bot-release-review/k-lani-bot-release-review.csproj"

# The owner's machine and network names live only in the repository guard's private term list, never in public code.
private_terms_source="$(git -C "$repo_root" rev-parse --path-format=absolute --git-common-dir)/info/repository-guard-private-terms"
[[ -f "$private_terms_source" ]] || { printf 'No private term list at %s; nothing was packed.\n' "$private_terms_source" >&2; exit 2; }
private_terms="$work/private-terms"
grep -v -e '^[[:space:]]*#' -e '^[[:space:]]*$' "$private_terms_source" | sed 's/^[[:space:]]*//; s/[[:space:]]*$//' > "$private_terms" || true

# Fails when a packed file names this machine, its user, its folders or a private term, which must never ship.
# A term found is not printed, so the log does not repeat it.
require_no_private_traces() {
    local package=$1
    local file pattern
    while IFS= read -r -d '' file; do
        for pattern in "$repo_root" "$HOME" "$work" "$(hostname)"; do
            if strings "$file" | grep -qF -- "$pattern"; then
                printf 'Private trace %s found in %s; nothing was packed.\n' "$pattern" "$file" >&2
                exit 3
            fi
        done
        if [[ -s "$private_terms" ]] && strings "$file" | grep -qiwF -f "$private_terms"; then
            printf 'A private term was found in %s; nothing was packed.\n' "$file" >&2
            exit 3
        fi
    done < <(find "$package" -type f -print0)
}

write_package_json() {
    node - "$@" <<'SCRIPT'
const [file, name, version, description, os, cpu, extra] = process.argv.slice(2);
const manifest = {
  name, version, description,
  license: 'SEE LICENSE IN LICENSE.md',
  homepage: 'https://k-lani.com',
  repository: { type: 'git', url: 'git+https://github.com/MarvKalani/k-lani-bot.git' },
  ...(os ? { os: [os], cpu: [cpu] } : {}),
  ...JSON.parse(extra),
};
require('node:fs').writeFileSync(file, `${JSON.stringify(manifest, null, 2)}\n`);
SCRIPT
}

copy_legal_texts() {
    local package=$1
    cp "$source_tree/LICENSE.md" "$package/LICENSE.md"
    cp "$source_tree/docs/legal/OPERATOR-SAFETY.md" "$package/OPERATOR-SAFETY.md"
}

# One self-contained single-file binary, its runtime license notices and a package that installs only on its platform.
pack_platform() {
    local runtime=$1 framework=$2 npm_os=$3 npm_cpu=$4 executable=$5
    local name="@k-lani/bot-$npm_os-$npm_cpu"
    local package="$work/bot-$npm_os-$npm_cpu"
    mkdir -p "$package/bin"
    dotnet publish src/k-lani-bot-node/k-lani-bot-node.csproj -c Release -f "$framework" -r "$runtime" \
        "-p:TargetFrameworks=$framework" --self-contained true -p:DebugType=None -p:DebugSymbols=false \
        -p:ContinuousIntegrationBuild=true "-p:PathMap=$source_tree=/_/src" -warnaserror --nologo -o "$work/publish-$runtime" \
        > "$output/publish-$runtime.log" 2>&1
    cp "$work/publish-$runtime/$executable" "$package/bin/$executable"
    chmod 755 "$package/bin/$executable"
    dotnet run --project "$review_project" --verbosity quiet -- notices \
        src/k-lani-bot-node/obj/project.assets.json "$package/THIRD-PARTY-NOTICES.txt" "$runtime"
    copy_legal_texts "$package"
    printf '# %s\n\nThe %s binary of [k-lani-bot](https://www.npmjs.com/package/k-lani-bot). Install `k-lani-bot` instead.\n' \
        "$name" "$runtime" > "$package/README.md"
    write_package_json "$package/package.json" "$name" "$npm_version" "k-lani-bot binary for $runtime" "$npm_os" "$npm_cpu" \
        '{"files":["bin","LICENSE.md","OPERATOR-SAFETY.md","THIRD-PARTY-NOTICES.txt","README.md"],"publishConfig":{"access":"public"}}'
    require_no_private_traces "$package"
    (cd "$package" && npm pack --pack-destination "$output" > /dev/null)
}

pack_launcher() {
    local package="$work/k-lani-bot"
    mkdir -p "$package"
    cp -r "$source_tree/modules/npm-package/launcher" "$source_tree/modules/npm-package/lib" "$package/"
    chmod 755 "$package/launcher/k-lani-bot.mjs"
    cp "$source_tree/README.md" "$package/README.md"
    copy_legal_texts "$package"
    local extra
    extra=$(printf '{"type":"module","bin":{"k-lani-bot":"launcher/k-lani-bot.mjs"},"engines":{"node":">=18"},"files":["launcher","lib",%s],"optionalDependencies":{"@k-lani/bot-linux-x64":"%s","@k-lani/bot-win32-x64":"%s"},"keywords":["mcp","rpa","desktop-automation","ai-agents","accessibility"]}' \
        '"LICENSE.md","OPERATOR-SAFETY.md","README.md"' "$npm_version" "$npm_version")
    write_package_json "$package/package.json" k-lani-bot "$npm_version" \
        "Your AI learns a desktop program once, then does the whole task in one MCP call." "" "" "$extra"
    require_no_private_traces "$package"
    (cd "$package" && npm pack --pack-destination "$output" > /dev/null)
}

pack_platform linux-x64 net10.0 linux x64 k-lani-bot-node
pack_platform win-x64 net10.0-windows win32 x64 k-lani-bot-node.exe
pack_launcher
printf '%s\n' "$source_commit" > "$output/source-commit.txt"
(cd "$output" && sha256sum ./*.tgz > SHA256SUMS)
printf 'Packed for review (not published):\n'
ls -l "$output"/*.tgz
