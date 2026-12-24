# For the publisher: lists a package's files with their digests and signs the list. Needs PowerShell 7.
# The private key stays with the publisher and never enters the repository.
param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PrivateKey
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $Package).Path
$files = Get-ChildItem $root -Recurse -File | Where-Object Name -notin 'release.json', 'release.sig' | Sort-Object FullName | ForEach-Object {
    @{ path = $_.FullName.Substring($root.Length + 1); sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$bytes = [Text.Encoding]::UTF8.GetBytes((@{ version = $Version; files = @($files) } | ConvertTo-Json -Depth 4))
[IO.File]::WriteAllBytes((Join-Path $root 'release.json'), $bytes)
$key = [Security.Cryptography.ECDsa]::Create()
$key.ImportFromPem((Get-Content $PrivateKey -Raw))
[IO.File]::WriteAllBytes((Join-Path $root 'release.sig'), $key.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256))
