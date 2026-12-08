#requires -Version 7.0
[CmdletBinding()]
param(
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._-]{0,80}$')]
    [string]$ReleaseName = 'GameTranslator-portable-win-x64',
    [string]$ReleaseRoot = (Join-Path $PSScriptRoot '..\artifacts\releases\portable'),
    [string]$BootstrapSourceDirectory
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$ReleaseRoot = [IO.Path]::GetFullPath($ReleaseRoot)
$container = Join-Path $ReleaseRoot $ReleaseName
$app = Join-Path $container 'GameTranslator'
$archive = Join-Path $container "$ReleaseName.zip"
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

$catalogPath = Join-Path $repository 'src\GameTranslator.Infrastructure\Ocr\portable-gpu-artifacts.json'
$catalog = Get-Content -LiteralPath $catalogPath -Raw | ConvertFrom-Json
$bootstrapDirectory = Join-Path $app 'ocr-bootstrap'
New-Item -ItemType Directory -Path $bootstrapDirectory | Out-Null
$bootstrapArtifacts = @($catalog.python) + @($catalog.wheels | Where-Object {
    $_.bytes -lt 100000000 -and $_.file -notlike 'nvidia_*'
}) + @($catalog.model)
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
Initial component downloads and translation require an internet connection.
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

$maxPortableBytes = 500000000L
$unpackedBytes = (Get-ChildItem -LiteralPath $app -File -Recurse | Measure-Object -Property Length -Sum).Sum
if ($unpackedBytes -gt $maxPortableBytes) {
    throw "The unpacked portable build exceeds the 500 MB budget ($unpackedBytes bytes)."
}

Compress-Archive -LiteralPath $app -DestinationPath $archive -CompressionLevel Optimal
if ((Get-Item -LiteralPath $archive).Length -gt $maxPortableBytes) {
    throw "The portable ZIP exceeds the 500 MB budget."
}
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $container 'SHA256SUMS.txt') -Value "$hash  $ReleaseName.zip" -Encoding ascii
Write-Host "Portable ZIP created at $archive"
