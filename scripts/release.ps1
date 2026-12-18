param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,

    [string]$OutputDir = "dist\releases",
    [switch]$SkipTests,
    [switch]$PublishGitHub,
    [string]$RepoUrl = "https://github.com/xFINISHx/SMonitor",
    [string]$Token = $env:GITHUB_TOKEN,
    [string]$ReleaseNotes = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root

try {
    $localDotnet = Join-Path $root ".tools\dotnet"
    if (Test-Path (Join-Path $localDotnet "dotnet.exe")) {
        $env:DOTNET_ROOT = $localDotnet
        $env:PATH = "$localDotnet;$env:PATH"
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
    $env:DOTNET_NOLOGO = "1"

    $vpk = Join-Path $root ".tools\vpk\vpk.exe"
    if (-not (Test-Path $vpk)) {
        $cmd = Get-Command vpk -ErrorAction SilentlyContinue
        if (-not $cmd) { throw "vpk.exe not found. Install via: dotnet tool install --tool-path .tools\vpk vpk" }
        $vpk = $cmd.Source
    }

    if ($PublishGitHub -and [string]::IsNullOrWhiteSpace($Token)) {
        throw "GitHub token is required for -PublishGitHub (pass -Token or set `$env:GITHUB_TOKEN)."
    }

    $csprojPath = Join-Path $root "src\SMonitor.App\SMonitor.App.csproj"
    $xml = Get-Content $csprojPath -Raw -Encoding UTF8
    $xml = [regex]::Replace($xml, '<Version>[^<]+</Version>', "<Version>$Version</Version>")
    $xml = [regex]::Replace($xml, '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$Version.0</AssemblyVersion>")
    $xml = [regex]::Replace($xml, '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$Version.0</FileVersion>")
    Set-Content $csprojPath $xml -Encoding UTF8 -NoNewline

    if (-not $SkipTests) {
        Write-Host "==> Running tests..." -ForegroundColor Cyan
        dotnet test (Join-Path $root "tests\SMonitor.Tests\SMonitor.Tests.csproj") -c Release
        if ($LASTEXITCODE -ne 0) { throw "Tests failed with exit code $LASTEXITCODE" }
    }

    $pubDir = Join-Path $root "dist\publish"
    if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
    New-Item -ItemType Directory -Force $pubDir | Out-Null

    Write-Host "==> Publishing SMonitor v$Version (win-x64, self-contained)..." -ForegroundColor Cyan
    dotnet publish $csprojPath -c Release -r win-x64 --self-contained true -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    $outPath = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $root $OutputDir }
    New-Item -ItemType Directory -Force $outPath | Out-Null

    if ($PublishGitHub) {
        Write-Host "==> Checking previous GitHub release for delta generation..." -ForegroundColor Cyan
        try {
            & $vpk download github --repoUrl $RepoUrl --outputDir $outPath 2>$null | Out-Null
        } catch {
            Write-Host "    (No previous release found yet; building full package.)" -ForegroundColor DarkGray
        }
    }

    Write-Host "==> Packing Velopack installer & release feed..." -ForegroundColor Cyan
    $icon = Join-Path $root "src\SMonitor.App\Resources\app.ico"
    & $vpk pack `
        --packId SMonitor `
        --packVersion $Version `
        --packDir $pubDir `
        --mainExe SMonitor.exe `
        --runtime win-x64 `
        --icon $icon `
        --outputDir $outPath `
        --packTitle "SMonitor"
    if ($LASTEXITCODE -ne 0) { throw "vpk pack failed with exit code $LASTEXITCODE" }

    Write-Host "`n==> Release artifacts in $outPath :" -ForegroundColor Green
    Get-ChildItem $outPath | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length / 1MB, 2)}} | Format-Table -AutoSize

    if ($PublishGitHub) {
        if ($RepoUrl -notmatch 'github\.com/([^/]+)/([^/]+?)(?:\.git)?/?$') {
            throw "Invalid GitHub RepoUrl: $RepoUrl"
        }
        $owner = $Matches[1]
        $repo = $Matches[2]
        $tag = "v$Version"
        $headers = @{
            Authorization = "Bearer $Token"
            "User-Agent"  = "SMonitor-Release"
            Accept        = "application/vnd.github+json"
        }

        $bodyText = if (-not [string]::IsNullOrWhiteSpace($ReleaseNotes)) { $ReleaseNotes } else {
@"
## SMonitor v$Version

### 🇬🇧 Downloads
- **Installer (recommended, with automatic updates):** ``SMonitor-win-Setup.exe``
- **Portable archive:** ``SMonitor-win-Portable.zip``

### 🇷🇺 Установка
- **Установщик (рекомендуется, с автообновлением):** ``SMonitor-win-Setup.exe``
- **Портативная версия:** ``SMonitor-win-Portable.zip``
"@
        }

        $rel = $null
        try {
            $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$owner/$repo/releases/tags/$tag" -Headers $headers -Method Get
            Write-Host "==> Updating existing GitHub release $tag..." -ForegroundColor Cyan
        } catch {
            Write-Host "==> Creating GitHub release $tag..." -ForegroundColor Cyan
            $payload = @{
                tag_name   = $tag
                name       = "SMonitor $tag"
                body       = $bodyText
                draft      = $false
                prerelease = $false
            } | ConvertTo-Json -Depth 4
            $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$owner/$repo/releases" -Headers $headers -Method Post -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) -ContentType "application/json; charset=utf-8"
        }

        $uploadBase = ($rel.upload_url -replace '\{\?name,label\}$', '')
        $existingAssets = @{}
        foreach ($a in ($rel.assets | Where-Object { $_ })) { $existingAssets[$a.name] = $a.id }

        foreach ($file in Get-ChildItem $outPath -File) {
            if ($existingAssets.ContainsKey($file.Name)) {
                $delId = $existingAssets[$file.Name]
                Invoke-RestMethod -Uri "https://api.github.com/repos/$owner/$repo/releases/assets/$delId" -Headers $headers -Method Delete | Out-Null
            }
            Write-Host "    Uploading $($file.Name) ($([math]::Round($file.Length / 1MB, 2)) MB)..."
            $uploadUri = "${uploadBase}?name=$([uri]::EscapeDataString($file.Name))"
            Invoke-RestMethod -Uri $uploadUri -Headers $headers -Method Post -InFile $file.FullName -ContentType "application/octet-stream" | Out-Null
        }

        Write-Host "==> Published: $($rel.html_url)" -ForegroundColor Green
    }
}
finally {
    Pop-Location
}
