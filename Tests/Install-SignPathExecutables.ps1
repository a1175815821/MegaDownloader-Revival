param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('release-signing', 'test-signing')]
    [string]$SigningPolicy,
    [string]$SignedSingle = 'signpath-output/single/MegaDownloader-single.exe',
    [string]$SignedPortable = 'signpath-output/portable/MegaDownloader-portable.exe',
    [string]$BuildOutput = 'bin/Release',
    [string]$PortableBuildOutput = 'bin/Release/portable'
)

$ErrorActionPreference = 'Stop'
$items = @(
    @{ Name = 'Single'; Signed = $SignedSingle; Target = (Join-Path $BuildOutput 'MegaDownloader.exe') },
    @{ Name = 'Portable'; Signed = $SignedPortable; Target = (Join-Path $PortableBuildOutput 'MegaDownloader.exe') }
)
$allowedStatuses = @('Valid')
if ($SigningPolicy -eq 'test-signing') { $allowedStatuses += 'NotTrusted' }
$signerThumbprint = $null

# Validate both files before replacing either build output.
foreach ($item in $items) {
    foreach ($path in @($item.Signed, $item.Target)) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Missing executable: $path"
        }
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $item.Signed
    if ($null -eq $signature.SignerCertificate -or $signature.SignatureType -ne 'Authenticode') {
        throw "Missing embedded Authenticode signature: $($item.Signed)"
    }
    if ($allowedStatuses -notcontains $signature.Status.ToString()) {
        throw "Invalid $SigningPolicy signature on $($item.Signed): $($signature.Status) - $($signature.StatusMessage)"
    }
    if ($null -eq $signature.TimeStamperCertificate) {
        throw "Missing Authenticode timestamp: $($item.Signed)"
    }
    if ($signerThumbprint -and $signerThumbprint -ne $signature.SignerCertificate.Thumbprint) {
        throw 'The two executables were signed with different certificates.'
    }
    $signerThumbprint = $signature.SignerCertificate.Thumbprint
    $expectedVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path -LiteralPath $item.Target).Path).FileVersion
    $actualVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path -LiteralPath $item.Signed).Path).FileVersion
    if ([string]::IsNullOrWhiteSpace($expectedVersion) -or $actualVersion -ne $expectedVersion) {
        throw "Signed executable version differs from its build input: $($item.Signed)"
    }
    Write-Host "$($item.Name): $($signature.Status); signer=$($signature.SignerCertificate.Subject); thumbprint=$signerThumbprint"
}

foreach ($item in $items) {
    Copy-Item -LiteralPath $item.Signed -Destination $item.Target -Force
}
Write-Host "Installed both $SigningPolicy executables. Packaging and final hashes must run after this step."
