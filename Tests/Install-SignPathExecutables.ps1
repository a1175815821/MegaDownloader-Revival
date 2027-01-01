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
if (-not ('SignPath.AuthenticodeTrust' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'SignPathAuthenticodeTrust.cs')
}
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
    $trustStatus = [SignPath.AuthenticodeTrust]::VerifyFile((Resolve-Path -LiteralPath $item.Signed).Path)
    $validSignature = $signature.Status.ToString() -eq 'Valid' -and $trustStatus -eq 0
    # PowerShell may map CERT_E_UNTRUSTEDROOT to UnknownError instead of NotTrusted.
    $untrustedTestRoot = $SigningPolicy -eq 'test-signing' -and
        @('NotTrusted', 'UnknownError') -contains $signature.Status.ToString() -and
        $trustStatus -eq [SignPath.AuthenticodeTrust]::UntrustedRoot
    if (-not ($validSignature -or $untrustedTestRoot)) {
        throw ("Invalid {0} signature on {1}: {2}; WinVerifyTrust=0x{3:X8} - {4}" -f $SigningPolicy, $item.Signed, $signature.Status, $trustStatus, $signature.StatusMessage)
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
    Write-Host ("{0}: {1}; WinVerifyTrust=0x{2:X8}; signer={3}; thumbprint={4}" -f $item.Name, $signature.Status, $trustStatus, $signature.SignerCertificate.Subject, $signerThumbprint)
}

foreach ($item in $items) {
    Copy-Item -LiteralPath $item.Signed -Destination $item.Target -Force
}
Write-Host "Installed both $SigningPolicy executables. Packaging and final hashes must run after this step."
