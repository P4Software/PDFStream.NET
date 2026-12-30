#Requires -Version 7.0
<#
.SYNOPSIS
    Checks the PDFium release behind the bblanchon.PDFium.Win32 package, and can update the third-party notices from it.

.DESCRIPTION
    THIRD-PARTY-NOTICES.md states what was checked for the PDFium build PDFStream.NET depends on, and reproduces the
    licence texts of that build. The NuGet package itself contains no licence files; they are in the release archives
    of the same build on GitHub (bblanchon/pdfium-binaries, release "chromium/<build>"). This script repeats those
    checks for a build, so that the statement can be made again, truthfully, for every PDFium update. One licence file,
    the 2.6 MB HTML page of the Rust Standard Library, is too large for the notices: it is kept, unchanged, as
    THIRD-PARTY-NOTICES-rust-library.html next to them, and the notices state its size and SHA-256. Run the script from
    anywhere:

        pwsh -File tools/check-pdfium-release.ps1

    For win-x64, win-x86 and win-arm64 it downloads the release archive and checks that:
      - the archive matches the SHA-256 digest GitHub publishes for the release asset;
      - bin/pdfium.dll in the archive is byte for byte the pdfium.dll in the NuGet package for that architecture;
      - LICENSE and every file in licenses/ are identical in all three archives;
      - VERSION is identical in all three archives and names the package version;
      - the build settings file args.gn differs only in target_cpu.

    When all of that passed, and without -UpdateNotices, one more check looks at the repository: whether
    THIRD-PARTY-NOTICES-rust-library.html is byte for byte the archive's licenses/rust-library.html, and whether the
    size and SHA-256 written in THIRD-PARTY-NOTICES.md are those of that file. It is made only for the PDFium version
    the notices describe; for any other version a line says that it was left out.

    It prints one line per check and a summary, and ends with exit code 1 if any check failed. It writes only to its
    working folder (and, with -UpdateNotices, to the two notices files), and never runs anything from an archive. It
    needs PowerShell 7 on Windows, whose own tar.exe unpacks the archives, and access to github.com (without signing in)
    and, when the package is not in the NuGet package folder of this machine, to nuget.org.

    With -UpdateNotices, and only when every check of the release passed, it also writes into THIRD-PARTY-NOTICES.md:
    the package version, the release name, the "What was checked" paragraph with today's date, and all the licence
    texts, except that the section for the Rust Standard Library names the separate file with its size and SHA-256.
    That file it copies from the archive, byte for byte. Running it twice on one day gives the same two files. The
    table "Libraries compiled into pdfium.dll", the credit lines below it and the paragraphs about the Rust Standard
    Library need a person to read the licences and the Rust source, so they are not generated. The script stops when
    the release has a licence file it does not know, or no longer has one it expects: correct $licenceFiles below, and
    the table and the credit lines with it, then run it again.

    The archives also hold PDFium's public headers (include/*.h). The working folder is kept, so that they can be
    compared with those of the build used before; see "Updating PDFium" in CONTRIBUTING.md.
#>
[CmdletBinding()]
param(
    # The bblanchon.PDFium.Win32 version to check. The default is the one the library project depends on.
    [string] $PackageVersion,

    # Where the archives are downloaded and unpacked: a folder that is empty or does not exist yet, outside the
    # repository. The default is a new folder under the temporary folder.
    [string] $WorkingFolder,

    # Also write the version, the checked statement and the licence texts into the notices, and the separate file.
    [switch] $UpdateNotices,

    # The notices file to compare or write. THIRD-PARTY-NOTICES-rust-library.html is always the one in the same folder.
    [string] $NoticesPath = (Join-Path $PSScriptRoot '..' 'THIRD-PARTY-NOTICES.md')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$packageId = 'bblanchon.PDFium.Win32'
$repository = 'bblanchon/pdfium-binaries'
$architectures = 'x64', 'x86', 'arm64'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$NoticesPath = (Resolve-Path -LiteralPath $NoticesPath).ProviderPath
# GitHub's API refuses requests without a user agent. This one names the tool and nobody's identity.
$userAgent = 'check-pdfium-release'

# The licence file that is not reproduced in the notices because of its size, and the file next to the notices that is an
# exact copy of it.
$separateLicence = 'licenses/rust-library.html'
$separateName = 'THIRD-PARTY-NOTICES-rust-library.html'
$separatePath = Join-Path (Split-Path $NoticesPath) $separateName

# The licence files of a release, in the order the notices reproduce them, and the title of each one's section.
# "Redistributing pdfium.dll" in the notices names the first and the last section, so keep those two in place.
$licenceFiles = @(
    @{ File = 'LICENSE'; Title = 'pdfium-binaries packaging (MIT)' }
    @{ File = 'licenses/pdfium.txt'; Title = 'PDFium (BSD-3-Clause and Apache-2.0)' }
    @{ File = 'licenses/abseil.txt'; Title = 'Abseil (Apache-2.0)' }
    @{ File = 'licenses/agg23.txt'; Title = 'Anti-Grain Geometry 2.3' }
    @{ File = 'licenses/brotli.txt'; Title = 'Brotli (MIT)' }
    @{ File = 'licenses/dragonbox-Apache2-LLVM.txt'; Title = 'Dragonbox (Apache-2.0 with LLVM Exceptions)' }
    @{ File = 'licenses/dragonbox-Boost.txt'; Title = 'Dragonbox (Boost Software License 1.0)' }
    @{ File = 'licenses/fast_float.txt'; Title = 'fast_float (MIT)' }
    @{ File = 'licenses/freetype.txt'; Title = 'FreeType (FreeType Project License)' }
    @{ File = 'licenses/harfbuzz.txt'; Title = 'HarfBuzz ("Old MIT")' }
    @{ File = 'licenses/highway.txt'; Title = 'Highway (Apache-2.0)' }
    @{ File = 'licenses/icu.txt'; Title = 'ICU (Unicode License v3)' }
    @{ File = 'licenses/lcms.txt'; Title = 'Little CMS (MIT)' }
    @{ File = 'licenses/libjpeg_turbo.md'; Title = 'libjpeg-turbo (overview: IJG and BSD-3-Clause)' }
    @{ File = 'licenses/libjpeg_turbo.ijg'; Title = 'libjpeg-turbo (IJG License)' }
    @{ File = 'licenses/libyuv.txt'; Title = 'libyuv (BSD-3-Clause)' }
    @{ File = 'licenses/libopenjpeg.txt'; Title = 'OpenJPEG (BSD-2-Clause)' }
    @{ File = 'licenses/llvm-libc.txt'; Title = 'LLVM libc (Apache-2.0 with LLVM Exceptions)' }
    @{ File = 'licenses/rust-library.html'; Title = 'Rust Standard Library (copyright notices, an HTML page)' }
    @{ File = 'licenses/simdutf.txt'; Title = 'simdutf (MIT)' }
    @{ File = 'licenses/zlib.txt'; Title = 'zlib (zlib licence)' }
)

# Prints the line of one check and remembers a failure for the summary.
$script:failures = @()
$script:checks = 0
function Write-Check([bool] $passed, [string] $what) {
    $script:checks++
    if ($passed) { "ok      $what" } else { "FAILED  $what"; $script:failures += $what }
}

function Test-SameBytes([string] $first, [string] $second) {
    return [Linq.Enumerable]::SequenceEqual([IO.File]::ReadAllBytes($first), [IO.File]::ReadAllBytes($second))
}

# --- What to check, and where to put it ---

if (-not $PackageVersion) {
    $projectPath = Join-Path $repositoryRoot 'src' 'PDFStream.NET' 'PDFStream.NET.csproj'
    $property = @(([xml] (Get-Content -Raw -LiteralPath $projectPath)).SelectNodes('/Project/PropertyGroup/PdfiumPackageVersion'))
    if ($property.Count -ne 1) { throw "Expected one PdfiumPackageVersion property in $projectPath, found $($property.Count)." }
    $PackageVersion = $property[0].InnerText.Trim()
}
if ($PackageVersion -notmatch '^\d+\.\d+\.(\d+)$') { throw "'$PackageVersion' is not a $packageId version such as 162.0.8244." }
$release = "chromium/$($Matches[1])"

if (-not $WorkingFolder) { $WorkingFolder = Join-Path ([IO.Path]::GetTempPath()) "pdfium-release-$PackageVersion-$([Guid]::NewGuid().ToString('N').Substring(0, 8))" }
$WorkingFolder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($WorkingFolder)
$rootPrefix = $repositoryRoot.TrimEnd('\') + '\'
if (($WorkingFolder.TrimEnd('\') + '\').StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw "The working folder must be outside the repository: $WorkingFolder" }
if ((Test-Path -LiteralPath $WorkingFolder) -and @(Get-ChildItem -LiteralPath $WorkingFolder -Force).Count -gt 0) { throw "The working folder is not empty: $WorkingFolder" }
$null = New-Item -ItemType Directory -Force -Path $WorkingFolder

"Package:        $packageId $PackageVersion"
"Release:        $release of $repository"
"Working folder: $WorkingFolder"
''

# --- The archives: download, digest, unpack ---

$releaseInfo = Invoke-RestMethod -UserAgent $userAgent -Uri "https://api.github.com/repos/$repository/releases/tags/$([Uri]::EscapeDataString($release))"
$tar = Join-Path $env:SystemRoot 'System32' 'tar.exe'
$unpacked = @{}
foreach ($architecture in $architectures) {
    $archiveName = "pdfium-win-$architecture.tgz"
    $asset = @($releaseInfo.assets | Where-Object { $_.name -ceq $archiveName })
    if ($asset.Count -ne 1) { throw "Release $release has $($asset.Count) assets named $archiveName; expected one." }
    # Without a published digest there is nothing to check the download against.
    $digest = if ($asset[0].PSObject.Properties['digest']) { [string] $asset[0].digest } else { '' }
    if ($digest -notmatch '^sha256:([0-9a-f]{64})$') { throw "GitHub gives no SHA-256 digest for $archiveName of release $release (got '$digest')." }
    $expectedHash = $Matches[1]

    $archive = Join-Path $WorkingFolder $archiveName
    Invoke-WebRequest -UserAgent $userAgent -Uri "https://github.com/$repository/releases/download/$release/$archiveName" -OutFile $archive
    $actualHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    # An archive that is not the published one is not opened at all.
    if ($actualHash -cne $expectedHash) { throw "$archiveName does not match its published digest: it is $actualHash, not $expectedHash." }
    Write-Check $true "$archiveName matches its published SHA-256 digest ($expectedHash)"

    # Look before unpacking: only plain files and folders, and no name that could leave the folder.
    $names = @(& $tar -tzf $archive)
    if ($LASTEXITCODE -ne 0) { throw "tar could not list $archiveName." }
    $details = @(& $tar -tvzf $archive)
    if ($LASTEXITCODE -ne 0) { throw "tar could not list $archiveName." }
    $unsafe = @($names | Where-Object { $_ -match '^[\\/]|:|(^|[\\/])\.\.([\\/]|$)' }) + @($details | Where-Object { $_ -notmatch '^[-d]' -or $_ -match ' link to ' })
    if ($unsafe.Count -gt 0) { throw "$archiveName contains entries that are not unpacked for safety: $($unsafe -join ', ')" }

    $folder = Join-Path $WorkingFolder "win-$architecture"
    $null = New-Item -ItemType Directory -Path $folder
    & $tar -xzf $archive -C $folder
    if ($LASTEXITCODE -ne 0) { throw "tar could not unpack $archiveName." }
    foreach ($needed in 'bin/pdfium.dll', 'LICENSE', 'licenses', 'VERSION', 'args.gn') {
        if (-not (Test-Path -LiteralPath (Join-Path $folder $needed))) { throw "$archiveName has no $needed." }
    }
    $unpacked[$architecture] = $folder
}

# --- pdfium.dll: the archive's against the NuGet package's ---

# NuGet's package folder on this machine, or else the package from nuget.org.
$packagesFolder = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget' 'packages' }
$package = Join-Path $packagesFolder $packageId.ToLowerInvariant() $PackageVersion
if (Test-Path -LiteralPath $package) { $packageSource = 'the NuGet package folder' }
else {
    $packageSource = 'nuget.org'
    $lowerId = $packageId.ToLowerInvariant()
    $packageFile = Join-Path $WorkingFolder "$lowerId.$PackageVersion.nupkg"
    Invoke-WebRequest -UserAgent $userAgent -Uri "https://api.nuget.org/v3-flatcontainer/$lowerId/$PackageVersion/$lowerId.$PackageVersion.nupkg" -OutFile $packageFile
    $package = Join-Path $WorkingFolder 'nuget'
    # Only the three files that are compared are taken out of the package.
    $zip = [IO.Compression.ZipFile]::OpenRead($packageFile)
    try {
        foreach ($architecture in $architectures) {
            $entry = $zip.GetEntry("runtimes/win-$architecture/native/pdfium.dll")
            if ($null -eq $entry) { throw "The package has no pdfium.dll for win-$architecture." }
            $target = Join-Path $package 'runtimes' "win-$architecture" 'native' 'pdfium.dll'
            $null = New-Item -ItemType Directory -Force -Path (Split-Path $target)
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target)
        }
    } finally { $zip.Dispose() }
}
foreach ($architecture in $architectures) {
    $packaged = Join-Path $package 'runtimes' "win-$architecture" 'native' 'pdfium.dll'
    $same = (Test-Path -LiteralPath $packaged) -and (Test-SameBytes $packaged (Join-Path $unpacked[$architecture] 'bin' 'pdfium.dll'))
    Write-Check $same "bin/pdfium.dll in pdfium-win-$architecture.tgz is byte for byte the win-$architecture pdfium.dll of the NuGet package (from $packageSource)"
}

# --- Licence files, VERSION and args.gn: the same in all three archives ---

# "LICENSE" and "licenses/<file>", as they are named in the notices.
function Get-LicenceFileName([string] $folder) {
    'LICENSE'
    $licences = Join-Path $folder 'licenses'
    Get-ChildItem -LiteralPath $licences -Recurse -File -Force | ForEach-Object { 'licenses/' + [IO.Path]::GetRelativePath($licences, $_.FullName).Replace('\', '/') } | Sort-Object
}
$reference = $unpacked['x64']
$licenceNames = @(Get-LicenceFileName $reference)
foreach ($architecture in 'x86', 'arm64') {
    $otherNames = @(Get-LicenceFileName $unpacked[$architecture])
    $sameNames = ($licenceNames -join '|') -ceq ($otherNames -join '|')
    $different = @(if ($sameNames) { $licenceNames | Where-Object { -not (Test-SameBytes (Join-Path $reference $_) (Join-Path $unpacked[$architecture] $_)) } })
    $detail = if (-not $sameNames) { ': the lists of files differ' } elseif ($different.Count -gt 0) { ": $($different -join ', ') differ" } else { '' }
    Write-Check ($sameNames -and $different.Count -eq 0) "LICENSE and the $($licenceNames.Count - 1) files in licenses/ are identical in the x64 and $architecture archives$detail"
}

$expectedVersion = "$PackageVersion.0"
foreach ($architecture in $architectures) {
    # Four lines: MAJOR=, MINOR=, BUILD= and PATCH=.
    $parts = @(Get-Content -LiteralPath (Join-Path $unpacked[$architecture] 'VERSION') | Where-Object { $_ -match '=' } | ForEach-Object { ($_ -split '=', 2)[1].Trim() })
    $version = $parts -join '.'
    Write-Check ($version -ceq $expectedVersion) "VERSION in the $architecture archive is $version (expected $expectedVersion)"
}

# The settings of one build, without the target_cpu line.
function Get-BuildSetting([string] $architecture) { @(Get-Content -LiteralPath (Join-Path $unpacked[$architecture] 'args.gn') | Where-Object { $_ -notmatch '^\s*target_cpu\s*=' }) -join "`n" }
$sharedSettings = Get-BuildSetting 'x64'
foreach ($architecture in $architectures) {
    $cpu = @(Get-Content -LiteralPath (Join-Path $unpacked[$architecture] 'args.gn') | Where-Object { $_ -match '^\s*target_cpu\s*=' })
    $rightCpu = $cpu.Count -eq 1 -and $cpu[0] -match "=\s*`"$architecture`"\s*$"
    Write-Check ($rightCpu -and (Get-BuildSetting $architecture) -ceq $sharedSettings) "args.gn in the $architecture archive has $($cpu -join ', ') and otherwise the same settings as the x64 one"
}
"        args.gn without target_cpu: $($sharedSettings.Trim() -replace '\s*\n\s*', '; ')"

# --- Summary ---

# Size and SHA-256 of the separate file, as one line. The notices carry exactly this line, and
# .github/scripts/check-package.ps1 reads it there, so change both scripts together.
function Get-SeparateFileLine([string] $path) {
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    return "- ``$separateName``: $((Get-Item -LiteralPath $path).Length) bytes, SHA-256 ``$hash``"
}
$packageRowStart = '(?m)(?<=^\| Package \| \[`bblanchon\.PDFium\.Win32`\]\([^)\n]*\) )'

''
"The headers to compare with the earlier build are in $(Join-Path $reference 'include')"
if ($script:failures.Count -gt 0) {
    "$($script:failures.Count) of $script:checks checks FAILED for $packageId $PackageVersion ($release). THIRD-PARTY-NOTICES.md must not say they passed."
    exit 1
}

# --- The repository's copy of the separate file ---

# Not a check of the release, so it comes after those, and it must not stop -UpdateNotices, which puts it right. For a
# version the notices do not describe, such as a new one that is only being looked at, there is nothing to compare.
if (-not $UpdateNotices) {
    $written = [IO.File]::ReadAllText($NoticesPath).Replace("`r`n", "`n")
    if ($written -notmatch "$packageRowStart\*\*$([regex]::Escape($PackageVersion))\*\*") {
        "        $separateName was not compared: THIRD-PARTY-NOTICES.md does not describe $PackageVersion"
    }
    else {
        $archived = Join-Path $reference $separateLicence
        $wrong = @(
            if (-not (Test-Path -LiteralPath $archived)) { "the archive has no $separateLicence" }
            else {
                if (-not (Test-Path -LiteralPath $separatePath)) { 'the file is missing' }
                elseif (-not (Test-SameBytes $separatePath $archived)) { 'the file differs' }
                $lines = @($written -split "`n" | Where-Object { $_.StartsWith("- ``$separateName``:", [StringComparison]::Ordinal) })
                if ($lines.Count -ne 1 -or $lines[0] -cne (Get-SeparateFileLine $archived)) { 'the notices state another size or SHA-256, or none' }
            }
        )
        $detail = if ($wrong.Count -gt 0) { ": $($wrong -join '; ')" } else { '' }
        Write-Check ($wrong.Count -eq 0) "$separateName in the repository is byte for byte $separateLicence of the archives, and THIRD-PARTY-NOTICES.md states its size and SHA-256$detail"
        if ($wrong.Count -gt 0) {
            "The release passed its checks, but the repository's notices do not match it. Run this script with -UpdateNotices."
            exit 1
        }
    }
}
"All $script:checks checks passed for $packageId $PackageVersion ($release), with $($licenceNames.Count - 1) files in licenses/."
if (-not $UpdateNotices) { exit 0 }

# --- The notices ---

$unknown = @($licenceNames | Where-Object { @($licenceFiles.File) -cnotcontains $_ })
$missing = @($licenceFiles.File | Where-Object { $licenceNames -cnotcontains $_ })
if ($unknown.Count -gt 0 -or $missing.Count -gt 0) {
    throw "The licence files of $release are not the ones this script knows. New: $($unknown -join ', '). Gone: $($missing -join ', '). Correct `$licenceFiles in this script and the libraries table and credit lines in the notices, then run it again. The notices were not changed."
}

# Most licence files are UTF-8, but freetype.txt is Latin-1. Reading strictly as UTF-8 first tells them apart, so no
# character is silently replaced.
function Read-LicenceText([string] $path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    try { $text = [Text.UTF8Encoding]::new($false, $true).GetString($bytes) } catch { $text = [Text.Encoding]::Latin1.GetString($bytes) }
    return $text.TrimStart([char] 0xFEFF).Replace("`r`n", "`n").TrimEnd()
}

# Replaces the one place a pattern matches; anything but exactly one match means the notices changed shape.
function Set-OneMatch([string] $text, [string] $pattern, [string] $replacement, [string] $what) {
    $found = [regex]::Matches($text, $pattern)
    if ($found.Count -ne 1) { throw "Expected $what once in $NoticesPath, found it $($found.Count) times. The notices were not changed." }
    return $text.Substring(0, $found[0].Index) + $replacement + $text.Substring($found[0].Index + $found[0].Length)
}

$original = [IO.File]::ReadAllText($NoticesPath)
$notices = $original.Replace("`r`n", "`n")

$notices = Set-OneMatch $notices ($packageRowStart + '\*\*[^*\n]+\*\* \(PDFium from Chromium build \d+,') "**$PackageVersion** (PDFium from Chromium build $($release.Split('/')[1])," 'the version in the "Package" row'
$notices = Set-OneMatch $notices '(?<=\(release `)chromium/\d+(?=` of bblanchon/pdfium-binaries\))' $release 'the release name above "What was checked"'
$notices = Set-OneMatch $notices '(?m)(?<=^\| `bblanchon\.PDFium\.Win32` \+ PDFStream\.NET''s own P/Invoke \| )[\d.]+(?= \|)' $PackageVersion 'the version of the chosen package'

$statement = @"
What was checked, on $([DateTime]::Now.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)) with ``tools/check-pdfium-release.ps1``, for all three archives
(``pdfium-win-x64.tgz``, ``pdfium-win-x86.tgz`` and ``pdfium-win-arm64.tgz``): each archive matches the SHA-256
digest published on the release; the ``bin/pdfium.dll`` in each archive is byte for byte the ``pdfium.dll`` that
the NuGet package ships for that architecture; the ``LICENSE`` file and the $($licenceNames.Count - 1) files in ``licenses/`` are
identical in all three archives; ``VERSION`` is the same ($expectedVersion); and the build settings file
``args.gn`` differs only in ``target_cpu``. So the licence texts below, and the one in the separate file
``$separateName``, apply to all three binaries.
"@.Replace("`r`n", "`n")
$notices = Set-OneMatch $notices '(?ms)^What was checked, on .*?apply to all three binaries\.$' $statement 'the "What was checked" paragraph'

$sections = foreach ($licence in $licenceFiles) {
    if ($licence.File -ceq $separateLicence) {
        $separateText = @"
The text is not in this file because of its size. It is in a separate file next to this one, an exact copy of the
file in the release archive. The two belong together if that file has the size and the SHA-256 given here:

$(Get-SeparateFileLine (Join-Path $reference $licence.File))
"@.Replace("`r`n", "`n")
        "### $($licence.Title)`n`nSource: ``$($licence.File)`` in the ``$release`` release archive.`n`n$separateText`n`n"
        continue
    }
    $text = Read-LicenceText (Join-Path $reference $licence.File)
    # A code fence must be longer than any run of backticks inside it.
    $longest = @([regex]::Matches($text, '`+') | ForEach-Object { $_.Length } | Sort-Object -Descending) + 0 | Select-Object -First 1
    $fence = '`' * [Math]::Max(3, $longest + 1)
    "### $($licence.Title)`n`nSource: ``$($licence.File)`` in the ``$release`` release archive.`n`n${fence}text`n$text`n$fence`n`n"
}
$notices = Set-OneMatch $notices '(?ms)^### pdfium-binaries packaging \(MIT\)$.*?(?=^### \.NET runtime, System\.Drawing\.Common)' (-join $sections) 'the PDFium licence texts'

# The separate file first: bytes, not text, so that nothing in it can change.
if ((Test-Path -LiteralPath $separatePath) -and (Test-SameBytes $separatePath (Join-Path $reference $separateLicence))) { "$separatePath is already up to date." }
else {
    [IO.File]::WriteAllBytes($separatePath, [IO.File]::ReadAllBytes((Join-Path $reference $separateLicence)))
    "Updated $separatePath."
}

# Keep the line endings the file has.
if ($original.Contains("`r`n")) { $notices = $notices.Replace("`n", "`r`n") }
if ($notices -ceq $original) { "$NoticesPath is already up to date." }
else {
    [IO.File]::WriteAllText($NoticesPath, $notices, [Text.UTF8Encoding]::new($false))
    "Updated $NoticesPath. Check by hand that its libraries table, its credit lines and its paragraphs about the Rust Standard Library fit this build."
}
exit 0
