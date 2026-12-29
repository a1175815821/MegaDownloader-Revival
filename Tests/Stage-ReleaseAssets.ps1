param(
    [string]$BuildOutput = 'bin\Release',
    [string]$PortableBuildOutput = 'bin\Release\portable',
    [string]$Destination = 'artifacts',
    [switch]$TestStartup,
    [string]$VerifyDirectory,
    [ValidateSet('Single', 'Portable')][string]$ExpectedFlavor = 'Single'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$exeName = 'MegaDownloader.exe'
$configName = "$exeName.config"
$licenseName = 'MEGA-SDK-LICENSE.txt'
$nativeRoot = Join-Path $projectRoot 'Native\MegaAccount\prebuilt\x64'
$nativeNames = @('MegaAccountBridge.dll', 'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll')
[xml]$project = Get-Content -LiteralPath (Join-Path $projectRoot 'MegaDownloader.vbproj') -Raw
$managedFiles = @($project.Project.ItemGroup.Reference | Where-Object HintPath | ForEach-Object {
    Join-Path $projectRoot $_.HintPath
})
$nativeFiles = @($nativeNames | ForEach-Object { Join-Path $nativeRoot $_ })
$dllFiles = $managedFiles + $nativeFiles
$license = Join-Path $nativeRoot $licenseName
$static = [Reflection.BindingFlags]'Static, NonPublic'

function Assert-SameFile([string]$Actual, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Actual -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $Expected -Algorithm SHA256).Hash) {
        throw "Packaged file differs from its build input: $Actual"
    }
}

function Remove-VerificationDirectory([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\')
    $parent = [IO.Path]::GetDirectoryName($full)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ($parent -ne $tempRoot -or [IO.Path]::GetFileName($full) -notmatch '^MegaDownloader-(sdk|package)-[a-f0-9]{32}$') {
        throw "Refusing to remove a directory outside the verification temp root: $full"
    }
    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Recurse -Force }
}

function Assert-Version([string]$Path) {
    $actual = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path).FileVersion
    $expected = @($project.Project.PropertyGroup.ApplicationVersion | Where-Object { $_ })[0]
    if ($actual -ne $expected) { throw "Stale build: $Path is $actual; expected $expected" }
}

# Each flavor needs its own .NET Framework process: one AppDomain would reuse
# the first assembly with the same name and silently test the wrong flavor.
if ($VerifyDirectory) {
    $VerifyDirectory = (Resolve-Path -LiteralPath $VerifyDirectory).Path
    $exe = Join-Path $VerifyDirectory $exeName
    Assert-Version $exe
    $assembly = [Reflection.Assembly]::LoadFrom($exe)
    $loader = $assembly.GetType('MegaDownloader.DependencyLoader', $true)
    $single = [bool]$loader.GetField('IsSingleFile', $static).GetRawConstantValue()
    if ($single -ne ($ExpectedFlavor -eq 'Single')) { throw 'Wrong dependency build flavor.' }
        $manifestStream = $assembly.GetManifestResourceStream('MegaDownloader.Dependencies.sha256')
        if ($null -eq $manifestStream) { throw 'Dependency manifest is missing.' }
        $reader = [IO.StreamReader]::new($manifestStream)
        try {
            $manifest = @{}
            foreach ($line in ($reader.ReadToEnd() -split "\r?\n")) {
                if ($line) { $parts = $line.Split('|'); $manifest.Add($parts[0], $parts[1]) }
            }
        } finally { $reader.Dispose() }
        if ($manifest.Count -ne $dllFiles.Count) { throw 'Unexpected dependency manifest contents.' }
        $notice = $assembly.GetManifestResourceStream("MegaDownloader.$licenseName")
        if ($null -eq $notice) { throw 'Embedded SDK license is missing.' }
        try {
            if ((Get-FileHash -InputStream $notice -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $license -Algorithm SHA256).Hash) {
                throw 'Embedded SDK license differs from its source.'
            }
        } finally { $notice.Dispose() }
        $bundled = @($assembly.GetManifestResourceNames() | Where-Object { $_ -like 'MegaDownloader.Dependencies.*.gz' })
        if ($single -and $bundled.Count -ne $dllFiles.Count) { throw 'Incomplete embedded dependencies.' }
        if (-not $single -and $bundled.Count -ne 0) { throw 'Portable executable still embeds dependency payloads.' }
        foreach ($file in $dllFiles) {
            $name = [IO.Path]::GetFileName($file)
            $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($manifest[$name] -ne $hash) { throw "Incorrect dependency manifest hash: $name" }
            if ($single) {
                $resource = $assembly.GetManifestResourceStream("MegaDownloader.Dependencies.$name.gz")
                if ($null -eq $resource) { throw "Missing embedded DLL: $name" }
                $stream = [IO.Compression.GZipStream]::new($resource, [IO.Compression.CompressionMode]::Decompress)
                try {
                    if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) {
                        throw "Embedded DLL differs from its build input: $name"
                    }
                } finally { $stream.Dispose() }
            } else {
                $relative = if ($nativeNames -contains $name) { 'native\x64\' + $name } else { $name }
                Assert-SameFile (Join-Path $VerifyDirectory $relative) $file
            }
        }
    $probeRoot = Join-Path ([IO.Path]::GetTempPath()) ('MegaDownloader-package-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $probeRoot | Out-Null
    try {
        $probe = Join-Path $probeRoot 'PackageProbe.exe'
        $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
        $probeArgs = @('/nologo', '/target:exe', ('/out:' + $probe), '/r:System.Windows.Forms.dll',
            '/r:System.Drawing.dll', '/r:System.Core.dll', '/r:System.Xaml.dll')
        foreach ($name in @('PresentationCore', 'PresentationFramework', 'WindowsBase', 'WindowsFormsIntegration')) {
            $probeArgs += '/r:' + (Join-Path $framework "WPF\$name.dll")
        }
        $probeArgs += Join-Path $PSScriptRoot 'PackageProbe.cs'
        & (Join-Path $framework 'csc.exe') @probeArgs
        if ($LASTEXITCODE -ne 0) { throw 'Could not compile isolated package probe.' }
        # A single EXE must work without a sidecar config. Portable uses its own.
        if (-not $single) { Copy-Item -LiteralPath (Join-Path $VerifyDirectory $configName) -Destination "$probe.config" }
        $runArgs = @($exe, $ExpectedFlavor)
        if ($TestStartup) { $runArgs += 'main' }
        & $probe @runArgs
        if ($LASTEXITCODE -ne 0) { throw 'Isolated package runtime verification failed.' }
        if (-not $single) {
            $broken = Join-Path $probeRoot 'broken-portable'
            Copy-Item -LiteralPath $VerifyDirectory -Destination $broken -Recurse
            $bridge = Join-Path $broken 'native\x64\MegaAccountBridge.dll'
            $bytes = [IO.File]::ReadAllBytes($bridge)
            $bytes[$bytes.Length - 1] = $bytes[$bytes.Length - 1] -bxor 1
            [IO.File]::WriteAllBytes($bridge, $bytes)
            & $probe (Join-Path $broken $exeName) Portable native-reject
            if ($LASTEXITCODE -ne 0) { throw 'Corrupt native dependency was not rejected.' }
            Remove-Item -LiteralPath $bridge
            & $probe (Join-Path $broken $exeName) Portable native-reject
            if ($LASTEXITCODE -ne 0) { throw 'Missing native dependency was not rejected.' }
        }
        Write-Host "Verified $ExpectedFlavor payloads: $($dllFiles.Count) dependencies."
    } finally { Remove-VerificationDirectory $probeRoot }
    exit 0
}

$build = (Resolve-Path -LiteralPath $BuildOutput).Path
$portableBuild = (Resolve-Path -LiteralPath $PortableBuildOutput).Path
Assert-Version (Join-Path $build $exeName)
Assert-Version (Join-Path $portableBuild $exeName)
$stage = (New-Item -ItemType Directory -Path $Destination -Force).FullName
$work = Join-Path ([IO.Path]::GetTempPath()) ('MegaDownloader-package-' + [Guid]::NewGuid().ToString('N'))
$singleStage = Join-Path $work 'single file'
$portableStage = Join-Path $work 'portable folder'
$unpacked = Join-Path $work 'unpacked folder'
New-Item -ItemType Directory -Path $singleStage, (Join-Path $portableStage 'native\x64') | Out-Null
try {
    Copy-Item -LiteralPath (Join-Path $build $exeName) -Destination $singleStage
    foreach ($name in @($exeName, $configName)) {
        Copy-Item -LiteralPath (Join-Path $portableBuild $name) -Destination $portableStage
    }
    foreach ($file in $managedFiles) {
        $name = [IO.Path]::GetFileName($file)
        Assert-SameFile (Join-Path $portableBuild $name) $file
        Copy-Item -LiteralPath (Join-Path $portableBuild $name) -Destination $portableStage
    }
    foreach ($name in $nativeNames) {
        $relative = 'native\x64\' + $name
        Assert-SameFile (Join-Path $portableBuild $relative) (Join-Path $nativeRoot $name)
        Copy-Item -LiteralPath (Join-Path $portableBuild $relative) -Destination (Join-Path $portableStage 'native\x64')
    }
    Copy-Item -LiteralPath $license -Destination $portableStage
    $portableManifest = Join-Path $portableStage 'SHA256SUMS.txt'
    Get-ChildItem -LiteralPath $portableStage -File -Recurse | Sort-Object FullName | ForEach-Object {
        $relative = $_.FullName.Substring($portableStage.Length + 1).Replace('\', '/')
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $relative
    } | Set-Content -LiteralPath $portableManifest -Encoding Ascii

    $zipName = 'MegaDownloader-Revival-win-x86.zip'
    $zip = Join-Path $work $zipName
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($portableStage, $zip)
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $unpacked)
    $entries = @(Get-ChildItem -LiteralPath $unpacked -File -Recurse)
    if ($entries.Count -ne ($dllFiles.Count + 4)) { throw 'Unexpected portable ZIP contents.' }
    foreach ($file in $entries) {
        $relative = $file.FullName.Substring($unpacked.Length + 1)
        Assert-SameFile $file.FullName (Join-Path $portableStage $relative)
    }
    $powershell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    foreach ($flavor in @('Single', 'Portable')) {
        $directory = if ($flavor -eq 'Single') { $singleStage } else { $unpacked }
        $verifyArgs = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath,
                        '-VerifyDirectory', $directory, '-ExpectedFlavor', $flavor)
        if ($TestStartup) { $verifyArgs += '-TestStartup' }
        & $powershell @verifyArgs
        if ($LASTEXITCODE -ne 0) { throw "$flavor package verification failed." }
    }
    $singleExe = Join-Path $singleStage $exeName
    if ((Get-FileHash -LiteralPath $singleExe).Hash -eq (Get-FileHash -LiteralPath (Join-Path $unpacked $exeName)).Hash) {
        throw 'Single-file and portable executables must be independently built.'
    }
    Copy-Item -LiteralPath $singleExe -Destination (Join-Path $stage $exeName) -Force
    Copy-Item -LiteralPath $zip -Destination (Join-Path $stage $zipName) -Force
    @($exeName, $zipName) | ForEach-Object {
        (Get-FileHash -LiteralPath (Join-Path $stage $_) -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_
    } | Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS.txt') -Encoding Ascii
    Get-Item -LiteralPath (Join-Path $stage $exeName), (Join-Path $stage $zipName), (Join-Path $stage 'SHA256SUMS.txt') | Select-Object Name, Length
} finally {
    # Only this invocation's fresh temp directory is removed.
    Remove-VerificationDirectory $work
}
