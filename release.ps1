<#
  Publishes a Stream Dream release that installed copies pick up through the auto-updater.

  1. Bump <Version> in StreamDream/StreamDream.csproj (for example 1.0.0 -> 1.1.0).
  2. Run from the repo root:  .\release.ps1 -Notes "What changed"
     Add -DryRun to build and check the exe without publishing.

  It builds the single-file exe, checks the exe carries that version, then creates release
  v<Version> on the GitHub repo with StreamDream.exe attached. Needs the GitHub CLI
  (winget install GitHub.cli, then gh auth login). Without it, upload publish\StreamDream.exe
  by hand to a new release tagged v<Version> on https://github.com/ConorWHart/StreamDream/releases.
#>
param(
    [string]$Notes = "",
    [string]$Repo = "ConorWHart/StreamDream",
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$project = "StreamDream/StreamDream.csproj"
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Set <Version> in $project to a version like 1.2.0 (found '$version')."
}
$tag = "v$version"
Write-Host "Building Stream Dream $version..."

dotnet publish $project -c Release -o publish
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$exe = Join-Path $PSScriptRoot "publish\StreamDream.exe"
$fileVersion = (Get-Item $exe).VersionInfo.FileVersion
if (-not $fileVersion -or -not $fileVersion.StartsWith($version)) {
    throw "publish\StreamDream.exe reports version '$fileVersion', expected $version."
}
Write-Host "Built $exe ($fileVersion)."

if ($DryRun) {
    Write-Host "Dry run: not publishing."
    return
}

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI (gh) not found. Upload $exe by hand to a release tagged $tag on https://github.com/$Repo."
}

gh release view $tag --repo $Repo *> $null
if ($LASTEXITCODE -eq 0) {
    throw "Release $tag already exists on $Repo. Bump <Version> in $project first."
}

if (-not $Notes) { $Notes = "Stream Dream $version" }
gh release create $tag $exe --repo $Repo --title "Stream Dream $version" --notes $Notes
if ($LASTEXITCODE -ne 0) { throw "gh release create failed." }

Write-Host "Published $tag. Running copies will update within about 6 hours, or at their next launch."
