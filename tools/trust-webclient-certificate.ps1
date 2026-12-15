<#
.SYNOPSIS
    Makes the certificate the Windows WebClient tests need, and trusts it for
    this Windows user - once per machine.

.DESCRIPTION
    Windows' WebClient (the network drive of the Explorer) sends HTTP Basic
    only over HTTPS, and over HTTPS only to a certificate Windows trusts. The
    targets of the conformance tests make a new certificate for every run;
    the WebClient tests (interop/MimirInterop.WebDav.Tests/WebClientTests.cs)
    take this one instead, and are skipped where it is not there.

    The certificate is for "localhost", 127.0.0.1 and ::1 only, and is no
    certificate authority: it cannot vouch for anything else. Its private key
    stays in this user's profile, in
    %LOCALAPPDATA%\MimirConformanceTests\webclient-localhost.pfx (no password;
    the file is this user's alone). Trusting it puts its public part into
    "Trusted Root Certification Authorities" of this user - Windows asks to
    confirm that in a dialog.

    -Remove takes it out of the trust store again and deletes the file.

    Written for Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\trust-webclient-certificate.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\trust-webclient-certificate.ps1 -Remove
#>

[CmdletBinding()]
param(
    [switch] $Remove
)

$ErrorActionPreference = 'Stop'

$subject = 'CN=localhost, O=Mimir Conformance Tests WebClient'
$folder  = Join-Path $env:LOCALAPPDATA 'MimirConformanceTests'
$pfx     = Join-Path $folder 'webclient-localhost.pfx'

function Open-RootStore {
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store('Root', 'CurrentUser')
    $store.Open('ReadWrite')
    return $store
}


if ($Remove) {

    $store = Open-RootStore
    try {
        foreach ($certificate in @($store.Certificates | Where-Object { $_.Subject -eq $subject })) {
            Write-Host "Removing $($certificate.Thumbprint) from this user's trusted roots (Windows asks to confirm)."
            $store.Remove($certificate)
        }
    }
    finally {
        $store.Close()
    }

    if (Test-Path $pfx) {
        Remove-Item $pfx
        Write-Host "Deleted $pfx"
    }

    return

}


# Make it, unless there is one.
if (Test-Path $pfx) {

    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($pfx, '')
    Write-Host "Found $pfx ($($certificate.Thumbprint), valid until $($certificate.NotAfter))."

}
else {

    $rsa     = [System.Security.Cryptography.RSA]::Create(2048)
    $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
                   $subject, $rsa,
                   [System.Security.Cryptography.HashAlgorithmName]::SHA256,
                   [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)

    # No certificate authority; a server certificate, and for the loopback alone.
    $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension($false, $false, 0, $true)))
    $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension(
                                           ([System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor
                                            [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment), $true)))

    $usages = New-Object System.Security.Cryptography.OidCollection
    [void] $usages.Add((New-Object System.Security.Cryptography.Oid('1.3.6.1.5.5.7.3.1')))
    $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension($usages, $false)))

    $names = New-Object System.Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder
    $names.AddDnsName('localhost')
    $names.AddIpAddress([System.Net.IPAddress]::Loopback)
    $names.AddIpAddress([System.Net.IPAddress]::IPv6Loopback)
    $request.CertificateExtensions.Add($names.Build())

    $certificate = $request.CreateSelfSigned((Get-Date).AddMinutes(-5), (Get-Date).AddYears(2))

    New-Item -ItemType Directory -Force $folder | Out-Null
    [System.IO.File]::WriteAllBytes($pfx, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pkcs12))

    Write-Host "Made $pfx ($($certificate.Thumbprint), valid until $($certificate.NotAfter))."

}


# Trust it, unless it is trusted.
$store = Open-RootStore
try {

    if ($store.Certificates | Where-Object { $_.Thumbprint -eq $certificate.Thumbprint }) {
        Write-Host "It is trusted already."
    }
    else {
        Write-Host "Adding it to this user's trusted roots - confirm in the dialog Windows shows."
        $store.Add((New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(,$certificate.RawData)))
        Write-Host "Trusted."
    }

}
finally {
    $store.Close()
}
