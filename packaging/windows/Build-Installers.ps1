[CmdletBinding()]
param(
    [string]$EmqxZip,
    [string]$DotNet = (Join-Path $env:ProgramFiles 'dotnet/dotnet.exe')
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$output = Join-Path $repo 'bin/WindowsInstallers'
$workspace = Join-Path $repo 'bin/WindowsPackaging'
$scratch = Join-Path $workspace ([guid]::NewGuid().ToString('N'))
$cache = Join-Path $workspace 'downloads'
$toolDir = Join-Path $workspace 'tools'
$wixVersion = '6.0.2'
$emqxTag = 'v5.0.26'
$archiveName = 'emqx-5.0.26-windows-amd64.zip'
$archiveHash = 'AEDA4F2572F5B6481251CCFCA7523115E1F4E164F2EE2D7F6EC992D02942736B'

function Invoke-Checked($File, [string[]]$Arguments) {
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$File exited with code $LASTEXITCODE."
    }
}

function Get-CachedDownload($Uri, $Name) {
    $destination = Join-Path $cache $Name
    if (-not (Test-Path -LiteralPath $destination)) {
        Invoke-WebRequest -Uri $Uri -OutFile "$destination.download"
        Move-Item -LiteralPath "$destination.download" -Destination $destination -Force
    }
    return $destination
}

New-Item -ItemType Directory -Force -Path $output,$scratch,$cache,$toolDir | Out-Null
$wix = Join-Path $toolDir 'wix.exe'
$env:DOTNET_ROOT = Split-Path -Parent (Get-Item -LiteralPath $DotNet).FullName
$env:DOTNET_ROLL_FORWARD = 'Major'

Push-Location $repo
try {
    if (-not (Test-Path -LiteralPath $wix)) {
        Invoke-Checked $DotNet @('tool','install','wix','--version',$wixVersion,'--tool-path',$toolDir)
    }
    $extensions = @('WixToolset.UI.wixext','WixToolset.BootstrapperApplications.wixext','WixToolset.Util.wixext')
    Invoke-Checked $wix (@('extension','add','-g') + ($extensions | ForEach-Object { "$_/$wixVersion" }))

    if (-not $EmqxZip) {
        $EmqxZip = Get-CachedDownload "https://github.com/emqx/emqx/releases/download/$emqxTag/$archiveName" $archiveName
    }
    $EmqxZip = (Resolve-Path -LiteralPath $EmqxZip).Path
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $EmqxZip).Hash -ne $archiveHash) {
        throw "EMQX archive is not the official $emqxTag Windows x64 ZIP."
    }
    $vcRedist = Get-CachedDownload 'https://aka.ms/vc14/vc_redist.x64.exe' 'vc_redist.x64.exe'
    $signature = Get-AuthenticodeSignature -LiteralPath $vcRedist
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Microsoft Corporation') {
        throw 'The Microsoft Visual C++ Redistributable signature could not be verified.'
    }

    $pcPayload = Join-Path $scratch 'UpperComputer'
    $labPayload = Join-Path $scratch 'IotLinkLab'
    $launcherPayload = Join-Path $scratch 'Emqx'
    Invoke-Checked $DotNet @('msbuild','02-PC-UpperComputer/DHT11.csproj','-nologo','-restore','-t:Rebuild',
        '-p:Configuration=Release',"-p:OutDir=$pcPayload\",'-p:DebugType=None','-p:DebugSymbols=false')
    $publish = @('-c','Release','-r','win-x64','--self-contained','true','-p:DebugType=None','-p:DebugSymbols=false')
    Invoke-Checked $DotNet (@('publish','05-Testing-Tool/WinFormsApp1/WinFormsApp1.csproj','-o',$labPayload) + $publish)
    Invoke-Checked $DotNet (@('publish','03-EMQX-Server/MQTT.csproj','-o',$launcherPayload) + $publish)

    $emqxPayload = Join-Path $launcherPayload 'emqx'
    Expand-Archive -LiteralPath $EmqxZip -DestinationPath $emqxPayload
    $emqxConfig = Join-Path $emqxPayload 'etc/emqx.conf'
    if (-not (Test-Path -LiteralPath (Join-Path $emqxPayload 'bin/emqx.cmd'))) {
        throw 'The EMQX archive has an unexpected directory layout.'
    }
    # Give this instance a different Erlang node name from existing EMQX installations.
    $config = (Get-Content -Raw -LiteralPath $emqxConfig).Replace('name = "emqx@127.0.0.1"', 'name = "zyx_emqx@127.0.0.1"')
    Set-Content -LiteralPath $emqxConfig -Value $config -Encoding utf8NoBOM -NoNewline
    foreach ($notice in @('LICENSE','APL.txt','NOTICE')) {
        $noticePath = Get-CachedDownload "https://raw.githubusercontent.com/emqx/emqx/$emqxTag/$notice" "EMQX-$notice"
        Copy-Item -LiteralPath $noticePath -Destination (Join-Path $emqxPayload $notice)
    }
    $mqttLicense = Get-CachedDownload 'https://raw.githubusercontent.com/dotnet/MQTTnet/v4.3.7.1207/LICENSE' 'MQTTnet-LICENSE.txt'
    Copy-Item -LiteralPath $mqttLicense -Destination $pcPayload
    Copy-Item -LiteralPath $mqttLicense -Destination $labPayload

    $licenseRtf = Join-Path $scratch 'Project-License.rtf'
    $license = (Get-Content -Raw -LiteralPath (Join-Path $repo 'LICENSE')).Replace('\','\\').Replace('{','\{').Replace('}','\}')
    $license = -join ($license.ToCharArray() | ForEach-Object {
        if ([int]$_ -gt 127) { '\u' + [int16][char]$_ + '?' } else { $_ }
    })
    $license = $license -replace '\r?\n', '\par '
    Set-Content -LiteralPath $licenseRtf -Encoding ascii -Value ('{\rtf1\ansi\uc1 ' + $license + '}')

    $products = @(
        @{ Id='UpperComputer'; Name='智能温室 PC 上位机'; Start='智能温室 PC 上位机'; Exe='智能温室.exe'; Folder='ZYX-UpperComputer'; Icon='02-PC-UpperComputer/ICON/app_icon.ico'; Payload=$pcPayload },
        @{ Id='IotLinkLab'; Name='物联网链路调试台'; Start='物联网链路调试台'; Exe='IotLinkLab.exe'; Folder='ZYX-IotLinkLab'; Icon='05-Testing-Tool/WinFormsApp1/app.ico'; Payload=$labPayload },
        @{ Id='Emqx'; Name='EMQX 5.0.26 与一键启动器'; Start='启动 EMQX'; Exe='MQTT.exe'; Folder='ZYX-EMQX'; Icon='03-EMQX-Server/app.ico'; Payload=$launcherPayload }
    )
    $files = foreach ($app in $products) {
        $productVersion = (Get-Item -LiteralPath (Join-Path $app.Payload $app.Exe)).VersionInfo
        $version = "$($productVersion.FileMajorPart).$($productVersion.FileMinorPart).$($productVersion.FileBuildPart)"
        $icon = Join-Path $repo $app.Icon
        $msi = Join-Path $scratch "ZYX-$($app.Id)-$version-win-x64.msi"
        Invoke-Checked $wix @('build', (Join-Path $PSScriptRoot 'DesktopApp.wxs'),
            '-arch','x64','-culture','zh-CN','-ext','WixToolset.UI.wixext','-pdbtype','none',
            '-b',"Payload=$($app.Payload)",
            '-d',"AppId=$($app.Id)",'-d',"AppName=$($app.Name)",'-d',"AppVersion=$version",
            '-d',"StartName=$($app.Start)",'-d',"AppExe=$($app.Exe)",'-d',"InstallName=$($app.Folder)",
            '-d',"AppIcon=$icon",'-d',"LicenseRtf=$licenseRtf",'-out',$msi) | Out-Host
        $validate = @('msi','validate')
        if ($app.Id -eq 'Emqx') {
            # WiX Files uses file keypaths for the upstream tree. Each user has a private MSI
            # installation with non-advertised shortcuts, and EMQX's data/logs survive uninstall.
            $validate += @('-sice','ICE38','-sice','ICE64')
        }
        Invoke-Checked $wix ($validate + $msi) | Out-Host

        if ($app.Id -eq 'Emqx') {
            $bundle = Join-Path $scratch "ZYX-EMQX-5.0.26-Setup-$version-win-x64.exe"
            Invoke-Checked $wix @('build', (Join-Path $PSScriptRoot 'EmqxBundle.wxs'),
                '-arch','x64','-ext','WixToolset.BootstrapperApplications.wixext','-ext','WixToolset.Util.wixext','-pdbtype','none',
                '-d',"AppVersion=$version",'-d',"AppIcon=$icon",'-d',"EmqxMsi=$msi",
                '-d',"Redistributable=$vcRedist",'-out',$bundle) | Out-Host
            $bundle
        } else {
            $msi
        }
    }

    foreach ($file in $files) {
        Copy-Item -LiteralPath $file -Destination $output -Force
    }
    $files | ForEach-Object {
        $name = Split-Path -Leaf $_
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $output $name)).Hash.ToLowerInvariant()
        "$hash  $name"
    } | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
    Write-Host "Installers and checksums: $output"
} finally {
    Pop-Location
}
