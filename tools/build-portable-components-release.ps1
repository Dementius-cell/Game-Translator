#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]{0,80}$')]
    [string]$ReleaseName = 'GameTranslator-portable-win-x64',
    [string]$ReleaseRoot = (Join-Path $PSScriptRoot '..\artifacts\releases\portable'),
    [string]$BootstrapSourceDirectory,
    [switch]$RequireCleanSource,
    [switch]$VerifyOnly
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$ReleaseRoot = [IO.Path]::GetFullPath($ReleaseRoot)
$container = Join-Path $ReleaseRoot $ReleaseName
$app = Join-Path $container 'GameTranslator'
$archive = Join-Path $container "$ReleaseName.zip"
$checksum = Join-Path $container 'SHA256SUMS.txt'
$buildManifest = Join-Path $container 'mini-portable-build.json'
$maxPortableBytes = 500000000L
$catalogPath = Join-Path $repository 'src\GameTranslator.Infrastructure\Ocr\portable-gpu-artifacts.json'
$catalogText = (Get-Content -LiteralPath $catalogPath -Raw).Replace([string][char]13 + [char]10, [string][char]10)
$catalogHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
    [Text.Encoding]::UTF8.GetBytes($catalogText))).ToLowerInvariant()
$catalog = $catalogText | ConvertFrom-Json
$bootstrapDirectory = Join-Path $app 'ocr-bootstrap'
$bootstrapArtifacts = @($catalog.python) + @($catalog.wheels | Where-Object {
    $_.bytes -lt 100000000 -and $_.file -notlike 'nvidia_*'
}) + @($catalog.model)

$requiredArchiveFiles = @(
    'GameTranslator.UI.exe', 'GameTranslator.UI.runtimeconfig.json',
    'GameTranslator.Infrastructure.dll', 'coreclr.dll', 'PresentationFramework.dll',
    'e_sqlite3.dll', 'TesseractOCR.dll', 'x64/leptonica-1.85.0.dll', 'x64/tesseract55.dll',
    'candidate-detector/paddle_text_detector_worker.py', 'portable-components.enabled',
    'START-HERE.txt', 'COMPONENTS.txt', 'Apache-2.0.txt',
    'licenses/dotnet/Microsoft.NETCore.App/LICENSE.TXT',
    'licenses/dotnet/Microsoft.NETCore.App/THIRD-PARTY-NOTICES.TXT',
    'licenses/dotnet/Microsoft.WindowsDesktop.App/LICENSE'
)

function Test-MiniPortableArchive {
    param([Parameter(Mandatory)] [string] $ArchivePath)
    $archiveFile = Get-Item -LiteralPath $ArchivePath
    if ($archiveFile.Length -gt $maxPortableBytes) {
        throw 'The portable ZIP exceeds the 500 MB budget.'
    }

    $zip = [IO.Compression.ZipFile]::OpenRead($archiveFile.FullName)
    try {
        $files = [Collections.Generic.Dictionary[string, IO.Compression.ZipArchiveEntry]]::new([StringComparer]::OrdinalIgnoreCase)
        [long] $unpackedBytes = 0
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if ($name -notmatch '^GameTranslator/' -or $name -match '[\\:]|(^|/)\.\.(/|$)') {
                throw "Unexpected ZIP entry '$name'."
            }
            if (!$entry.Name) { continue }
            if ($name -match '(^|/)(Profiles|State|Cache|Reports|Diagnostics|tessdata|components|logs)(/|$)' -or
                $name -match '\.(traineddata|mp4|etl|log)$' -or
                ($name -notlike 'GameTranslator/ocr-bootstrap/*' -and
                    $name -match '\.(whl|pdiparams)$|/python\.exe$')) {
                throw "Unexpected private or downloaded file '$name'."
            }
            if (!$files.TryAdd($name, $entry)) { throw "Duplicate ZIP entry '$name'." }
            $unpackedBytes += $entry.Length
            if ($unpackedBytes -gt $maxPortableBytes) {
                throw 'The unpacked portable build exceeds the 500 MB budget.'
            }
        }

        foreach ($file in $requiredArchiveFiles) {
            if (!$files.ContainsKey("GameTranslator/$file")) { throw "ZIP is missing '$file'." }
        }

        $bundled = @($files.Keys | Where-Object { $_ -like 'GameTranslator/ocr-bootstrap/*' })
        if ($bundled.Count -ne $bootstrapArtifacts.Count) { throw 'Unexpected OCR bootstrap inventory.' }
        foreach ($artifact in $bootstrapArtifacts) {
            $entry = $null
            if (!$files.TryGetValue("GameTranslator/ocr-bootstrap/$($artifact.file)", [ref]$entry) -or
                $entry.Length -ne $artifact.bytes) {
                throw "Incorrect or missing bootstrap artifact '$($artifact.file)'."
            }
            $stream = $entry.Open()
            try { $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($hash -ne $artifact.sha256) { throw "SHA-256 mismatch for '$($artifact.file)'." }
        }
        return $unpackedBytes
    }
    finally { $zip.Dispose() }
}

function Get-MiniPortableSource {
    $commit = & git -C $repository rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the source commit.' }
    $changes = & git -C $repository status --porcelain --untracked-files=no
    if ($LASTEXITCODE -ne 0) { throw 'Could not check the source tree.' }
    [pscustomobject]@{ Commit = $commit; HasTrackedChanges = [bool]$changes }
}

if ($VerifyOnly) {
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ((Get-Content -LiteralPath $checksum -Raw).Trim() -cne "$hash  $ReleaseName.zip") {
        throw 'ZIP SHA-256 does not match SHA256SUMS.txt.'
    }
    $unpackedBytes = Test-MiniPortableArchive -ArchivePath $archive
    $manifest = Get-Content -LiteralPath $buildManifest -Raw | ConvertFrom-Json
    if ($manifest.archive.sha256 -cne $hash -or $manifest.archive.file -cne "$ReleaseName.zip" -or
        $manifest.archive.bytes -ne (Get-Item -LiteralPath $archive).Length -or
        $manifest.archive.unpackedBytes -ne $unpackedBytes -or
        $manifest.componentCatalogSha256 -ne $catalogHash) {
        throw 'Build manifest does not match the ZIP or the current component catalog.'
    }
    if ($RequireCleanSource) {
        $source = Get-MiniPortableSource
        if ($source.HasTrackedChanges -or $manifest.hasTrackedChanges -ne $false -or
            $manifest.sourceCommit -cne $source.Commit) {
            throw 'The archive must come from the current clean source commit.'
        }
    }
    Write-Host "Verified Mini Portable ZIP at $archive"
    return
}

$source = Get-MiniPortableSource
if ($RequireCleanSource -and $source.HasTrackedChanges) {
    throw 'Commit tracked changes before building a release archive.'
}
if (Test-Path -LiteralPath $container) {
    throw "Output already exists at '$container'. Specify a different release name."
}

New-Item -ItemType Directory -Path $app | Out-Null
& dotnet restore (Join-Path $repository 'GameTranslator.sln') -r win-x64
if ($LASTEXITCODE -ne 0) { throw "Runtime restore failed with exit code $LASTEXITCODE." }
$project = Join-Path $repository 'src\GameTranslator.UI\GameTranslator.UI.csproj'
& dotnet publish $project -c Release -r win-x64 --self-contained --no-restore -o $app
if ($LASTEXITCODE -ne 0) { throw "Portable application publish failed with exit code $LASTEXITCODE." }

$requiredFiles = @(
    'GameTranslator.UI.exe', 'GameTranslator.Infrastructure.dll', 'coreclr.dll',
    'PresentationFramework.dll', 'e_sqlite3.dll', 'TesseractOCR.dll',
    'candidate-detector\paddle_text_detector_worker.py'
)
foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $app $file) -PathType Leaf)) {
        throw "The portable publish is missing '$file'."
    }
}

$arch = Join-Path $app 'x64'
if (@(Get-ChildItem -LiteralPath $arch -File -Filter '*.dll').Count -lt 2) {
    throw 'The portable publish is missing the native Windows x64 Tesseract libraries.'
}

$blocked = @(Get-ChildItem -LiteralPath $app -File -Recurse |
    Where-Object { $_.Extension -in '.traineddata', '.whl', '.pdiparams' -or $_.Name -eq 'python.exe' })
if ($blocked.Count) { throw 'The portable publish unexpectedly contains downloadable OCR artifacts.' }

New-Item -ItemType Directory -Path $bootstrapDirectory | Out-Null
if ($BootstrapSourceDirectory) {
    $BootstrapSourceDirectory = (Resolve-Path -LiteralPath $BootstrapSourceDirectory).Path
}
$bootstrapArtifacts | ForEach-Object -ThrottleLimit 8 -Parallel {
    $artifact = $_
    $destination = Join-Path $using:bootstrapDirectory $artifact.file
    $sourceDirectory = $using:BootstrapSourceDirectory
    if ($sourceDirectory) {
        $source = Join-Path $sourceDirectory $artifact.file
        if ((Test-Path -LiteralPath $source -PathType Leaf) -and (Get-Item -LiteralPath $source).Length -eq $artifact.bytes -and
            (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -eq $artifact.sha256) {
            Copy-Item -LiteralPath $source -Destination $destination
            return
        }
    }
    $verified = $false
    foreach ($url in $artifact.urls) {
        try {
            Invoke-WebRequest -Uri $url -OutFile $destination -TimeoutSec 120 -ErrorAction Stop
            $file = Get-Item -LiteralPath $destination
            if ($file.Length -eq $artifact.bytes -and
                (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -eq $artifact.sha256) {
                $verified = $true
                break
            }
        }
        catch {
            Write-Verbose "Could not retrieve $($artifact.file) from $(([uri]$url).Host)."
        }
    }
    if (!$verified) {
        throw "Could not verify the bundled OCR artifact '$($artifact.file)'."
    }
}

foreach ($artifact in $bootstrapArtifacts) {
    $file = Get-Item -LiteralPath (Join-Path $bootstrapDirectory $artifact.file)
    if ($file.Length -ne $artifact.bytes -or (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne $artifact.sha256) {
        throw "The bundled OCR artifact '$($artifact.file)' failed final verification."
    }
}

Set-Content -LiteralPath (Join-Path $app 'portable-components.enabled') -Value '1' -Encoding UTF8
@"
Game Translator for Windows x64

Extract the entire GameTranslator folder, then run GameTranslator.UI.exe.
Open OCR components to check Microsoft Visual C++ x64, select a language and install the GPU runtime.
Initial component downloads and online translators require an internet connection.
For offline translation on CPU or GPU, select Hy-MT3 or TranslateGemma 4B in the Translation tab and download the offline translator.
Once the translator and the selected OCR components are ready, translation works offline.
For emergency Windows OCR, select Windows OCR and horizontal text in the profile.
"@ | Set-Content -LiteralPath (Join-Path $app 'START-HERE.txt') -Encoding UTF8

Copy-Item -LiteralPath (Join-Path $repository 'tools\paddle-runtime\Apache-2.0.txt') -Destination (Join-Path $app 'Apache-2.0.txt')
$assetIndex = Get-Content -LiteralPath (Join-Path (Split-Path $project) 'obj\project.assets.json') -Raw | ConvertFrom-Json
$frameworks = (Get-Content -LiteralPath (Join-Path $app 'GameTranslator.UI.runtimeconfig.json') -Raw |
    ConvertFrom-Json).runtimeOptions.includedFrameworks
$dotnetNotices = Join-Path $app 'licenses\dotnet'
foreach ($framework in $frameworks) {
    $package = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $packagePath = $assetIndex.packageFolders.PSObject.Properties.Name |
        ForEach-Object { Join-Path $_ "$package\$($framework.version)" } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (!$packagePath) { throw "Could not locate the runtime package '$package' for its notices." }
    $notices = @(Get-ChildItem -LiteralPath $packagePath -File | Where-Object Name -Match '^(license|third-party-notices)(\.txt)?$')
    if (!$notices.Count) { throw "Could not locate the license for '$package'." }
    $destination = Join-Path $dotnetNotices $framework.name
    New-Item -ItemType Directory -Path $destination | Out-Null
    foreach ($notice in $notices) {
        Copy-Item -LiteralPath $notice.FullName -Destination $destination
    }
}

@"
Third-party components in Game Translator Mini Portable

PP-OCRv6_medium_det is distributed by PaddlePaddle under Apache License 2.0.
Model and authorship information are available at https://huggingface.co/PaddlePaddle/PP-OCRv6_medium_det
The license is included in Apache-2.0.txt.

CPython 3.12.10 comes from https://www.python.org/downloads/release/python-31210/
The unmodified CPython archive and Python wheels retain their accompanying license files.
The .NET desktop runtime license and applicable notices are in licenses\dotnet.
Visual C++ and the NVIDIA SDK components are delivered separately from their published sources.
"@ | Set-Content -LiteralPath (Join-Path $app 'COMPONENTS.txt') -Encoding UTF8

$unpackedBytes = (Get-ChildItem -LiteralPath $app -File -Recurse | Measure-Object -Property Length -Sum).Sum
if ($unpackedBytes -gt $maxPortableBytes) {
    throw "The unpacked portable build exceeds the 500 MB budget ($unpackedBytes bytes)."
}

Compress-Archive -LiteralPath $app -DestinationPath $archive -CompressionLevel Optimal
$unpackedBytes = Test-MiniPortableArchive -ArchivePath $archive
$sourceAfterBuild = Get-MiniPortableSource
if ($source.Commit -ne $sourceAfterBuild.Commit -or ($RequireCleanSource -and $sourceAfterBuild.HasTrackedChanges)) {
    throw 'The source tree changed during the release build.'
}
$sdkVersion = & dotnet --version
if ($LASTEXITCODE -ne 0) { throw 'Could not read the .NET SDK version.' }

$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath $checksum -Value "$hash  $ReleaseName.zip" -Encoding ascii
[ordered]@{
    sourceCommit = $source.Commit
    hasTrackedChanges = $source.HasTrackedChanges -or $sourceAfterBuild.HasTrackedChanges
    dotnetSdk = $sdkVersion
    runtimeIdentifier = 'win-x64'
    componentCatalogSha256 = $catalogHash
    bundledOcrFiles = $bootstrapArtifacts.Count
    archive = @{
        file = "$ReleaseName.zip"
        bytes = (Get-Item -LiteralPath $archive).Length
        unpackedBytes = $unpackedBytes
        sha256 = $hash
    }
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $buildManifest -Encoding UTF8
Write-Host "Portable ZIP created at $archive"
