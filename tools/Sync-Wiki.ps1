param(
    [string]$WikiUrl = 'https://github.com/mazejk/AkisLink.wiki.git'
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot
$wikiSource = Join-Path $repoRoot 'wiki'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("akislink-wiki-" + [Guid]::NewGuid().ToString('N'))

try {
    git clone $WikiUrl $tmp
    if ($LASTEXITCODE -ne 0) {
        throw "Could not clone $WikiUrl. Make sure GitHub Wiki is enabled and initialized with at least one page at https://github.com/mazejk/AkisLink/wiki first."
    }
    Get-ChildItem -Path $tmp -Filter '*.md' | Remove-Item -Force
    Copy-Item -Path (Join-Path $wikiSource '*.md') -Destination $tmp -Force

    Push-Location $tmp
    try {
        git add -A
        git diff --cached --quiet
        if ($LASTEXITCODE -eq 0) {
            Write-Output 'GitHub Wiki is already up to date.'
        } else {
            git -c user.name='mazejk' -c user.email='mazejk@users.noreply.github.com' commit -m 'docs(wiki): sync AkisLink Wiki pages'
            git push origin HEAD
            Write-Output 'GitHub Wiki synced successfully.'
        }
    } finally {
        Pop-Location
    }
} finally {
    if (Test-Path -LiteralPath $tmp) {
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}
