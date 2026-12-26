[CmdletBinding()]
param(
    [string] $ArtifactsDirectory,
    [string] $OutputDirectory,
    [switch] $SkipCredentialCheck
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (-not $ArtifactsDirectory) { $ArtifactsDirectory = Join-Path $repository 'vendor/skykeep' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repository 'artifacts/nuget' }
$sdk = (Resolve-Path -LiteralPath $ArtifactsDirectory).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
$project = Join-Path $repository 'src/Skykeep.Sdk/Skykeep.Sdk.csproj'
$console = Join-Path $repository 'tools/Skykeep.Console/Skykeep.Console.csproj'
$configuration = [xml](Get-Content -LiteralPath (Join-Path $repository 'Directory.Build.props') -Raw)
$version = $configuration.Project.PropertyGroup.SkykeepUpstreamVersion
$packageVersion = $configuration.SelectSingleNode('/Project/PropertyGroup/SkykeepPackageVersion[not(@Condition)]').InnerText
$extended = Test-Path -LiteralPath (Join-Path $sdk 'notes-extended') -PathType Leaf
$extendedReminders = Test-Path -LiteralPath (Join-Path $sdk 'reminders-extended') -PathType Leaf
$extendedSync = Test-Path -LiteralPath (Join-Path $sdk 'sync-extended') -PathType Leaf
if ($extended) {
    $packageVersion = $configuration.Project.PropertyGroup.SkykeepExtendedNotesPackageVersion
}
$commit = $configuration.Project.PropertyGroup.SkykeepUpstreamCommit

function Invoke-DotNet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit code $LASTEXITCODE." }
}

$buildInfo = Get-Content -LiteralPath (Join-Path $sdk 'BUILD-INFO.txt')
foreach ($line in @("Skykeep version: v$version", "Skykeep commit: $commit", 'Target: x86_64-pc-windows-msvc')) {
    if ($line -cnotin $buildInfo) { throw "Unexpected SDK build information. Expected '$line'." }
}
$manifest = Get-Content -LiteralPath (Join-Path $sdk 'SHA256SUMS.txt')
$hasArm64 = Test-Path -LiteralPath (Join-Path $sdk 'native-arm64/quince_mobile.dll') -PathType Leaf
$verifiedFiles = @('BUILD-INFO.txt', 'LICENSE', 'skykeep-source.zip', 'bindings/quince_mobile.cs', 'native/quince_mobile.dll')
if ($hasArm64) {
    $verifiedFiles += 'native-arm64/quince_mobile.dll'
}
if ($extended) {
    if ('Windows Notes extension: 1' -cnotin $buildInfo) { throw 'Expected the Windows Notes extension.' }
    $verifiedFiles += 'notes-extended'
}
if ($extendedReminders) {
    if ('Windows Reminders extension: 1' -cnotin $buildInfo) { throw 'Expected the Windows Reminders extension.' }
    $verifiedFiles += 'reminders-extended'
}
if ($extendedSync) {
    if ('Windows Sync extension: 1' -cnotin $buildInfo) { throw 'Expected the Windows Sync extension.' }
    $verifiedFiles += 'sync-extended'
}
foreach ($file in $verifiedFiles) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $sdk $file)).Hash.ToLowerInvariant()
    if ("$hash  $file" -cnotin $manifest) { throw "SDK checksum mismatch for '$file'." }
}

New-Item -ItemType Directory -Force -Path $output | Out-Null
$sdkProperty = "-p:SkykeepArtifactsDirectory=$sdk"
Invoke-DotNet build $console -c Release --disable-build-servers $sdkProperty
$checkArguments = @('--offline-check')
if ($SkipCredentialCheck) { $checkArguments += '--skip-credential-check' }
Invoke-DotNet run --project $console -c Release --no-build $sdkProperty -- @checkArguments
Invoke-DotNet pack $project -c Release -o $output --disable-build-servers $sdkProperty
Copy-Item -LiteralPath (Join-Path $sdk 'BUILD-INFO.txt'),(Join-Path $sdk 'SHA256SUMS.txt') -Destination $output

$package = Join-Path $output "Skykeep.Windows.SDK.$packageVersion.nupkg"
$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $expectedEntries = @('lib/net8.0/Skykeep.Sdk.dll', 'runtimes/win-x64/native/quince_mobile.dll',
                         'sources/bindings/quince_mobile.cs', 'sources/skykeep-source.zip',
                         'sources/managed/src/Skykeep.Sdk/ICloudClient.cs',
                         'LICENSE', 'README.md', 'build-info/BUILD-INFO.txt', 'build-info/SHA256SUMS.txt',
                         'build-info/build-windows-sdk.yml')
    if ($hasArm64) {
        $expectedEntries += 'runtimes/win-arm64/native/quince_mobile.dll'
    }
    foreach ($entry in $expectedEntries) {
        if ($null -eq $archive.GetEntry($entry)) { throw "Missing package entry '$entry'." }
    }
}
finally {
    $archive.Dispose()
}

$scratch = [IO.Directory]::CreateTempSubdirectory('Skykeep-package-check-')
try {
    $consumerDirectory = Join-Path $scratch.FullName 'consumer'
    New-Item -ItemType Directory -Path $consumerDirectory | Out-Null
    Copy-Item -LiteralPath (Join-Path $repository 'tests/PackageSmoke/PackageSmoke.csproj'),
        (Join-Path $repository 'tests/PackageSmoke/Program.cs') -Destination $consumerDirectory
    $consumer = Join-Path $consumerDirectory 'PackageSmoke.csproj'
    $packages = Join-Path $scratch.FullName 'packages'
    $versionProperty = "-p:PackageUnderTestVersion=$packageVersion"
    Invoke-DotNet restore $consumer --source $output --packages $packages --disable-build-servers $versionProperty
    $consumerArguments = @($version)
    if ($extended) { $consumerArguments += 'notes-extended' }
    if ($extendedReminders) { $consumerArguments += 'reminders-extended' }
    if ($extendedSync) { $consumerArguments += 'sync-extended' }
    Invoke-DotNet run --project $consumer -c Release --no-restore $versionProperty -- @consumerArguments

    $published = Join-Path $scratch.FullName 'publish'
    $restoreConfig = Join-Path $scratch.FullName 'NuGet.Config'
    $feedPath = [Security.SecurityElement]::Escape($output)
    @"
<configuration>
  <packageSources>
    <clear />
    <add key="LocalSdk" value="$feedPath" />
    <add key="MicrosoftRuntime" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="LocalSdk">
      <package pattern="Skykeep.Windows.SDK" />
    </packageSource>
    <packageSource key="MicrosoftRuntime">
      <package pattern="Microsoft.*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath $restoreConfig -Encoding utf8
    Invoke-DotNet restore $consumer --configfile $restoreConfig `
        --packages $packages -r win-x64 --disable-build-servers '-p:SelfContained=false' $versionProperty
    Invoke-DotNet publish $consumer --no-restore -c Release -r win-x64 --self-contained false -o $published --disable-build-servers $versionProperty
    $dll = Join-Path $published 'quince_mobile.dll'
    if ((Get-FileHash -LiteralPath $dll).Hash -ne (Get-FileHash -LiteralPath (Join-Path $sdk 'native/quince_mobile.dll')).Hash) {
        throw 'The published DLL differs from the pinned engine.'
    }
    & (Join-Path $published 'PackageSmoke.exe') @consumerArguments
    if ($LASTEXITCODE -ne 0) { throw "Published package smoke test failed with exit code $LASTEXITCODE." }

    if ($hasArm64) {
        $publishedArm64 = Join-Path $scratch.FullName 'publish-arm64'
        Invoke-DotNet restore $consumer --configfile $restoreConfig `
            --packages $packages -r win-arm64 --disable-build-servers '-p:SelfContained=false' $versionProperty
        Invoke-DotNet publish $consumer --no-restore -c Release -r win-arm64 --self-contained false -o $publishedArm64 --disable-build-servers $versionProperty
        $arm64Dll = Join-Path $publishedArm64 'quince_mobile.dll'
        if ((Get-FileHash -LiteralPath $arm64Dll).Hash -ne (Get-FileHash -LiteralPath (Join-Path $sdk 'native-arm64/quince_mobile.dll')).Hash) {
            throw 'The published ARM64 DLL differs from the pinned ARM64 engine.'
        }
    }
}
finally {
    $scratch.Delete($true)
}

Write-Host "Validated $package"
