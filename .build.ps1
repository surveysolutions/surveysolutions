<#
.Synopsis
	Build script <https://github.com/nightroman/Invoke-Build>
#>

param(
    [ValidateSet('Docker', 'DockerHq', 'DockerDesigner', 'DockerWebTester', 
        'Packages', 'PackageHq', 'PackageExport', 'PackageWebTester', 'PackageDesigner',
        'PackageHqOffline', 'PackageHqAzure', 'PackageHqWindows',
        'Android', 'AndroidInterviewer', 'AndroidInterviewerWithMaps', 'AndroidSupervisor')]
    [string] $Tasks,    
    [string] $buildNumber = '42',
    [string] $androidKeyStore = $ENV:ANDROID_KEY_STORE,
    [string] $KeystorePassword = $ENV:ANDROID_SIGNING_KEY_PASS,
    [string] $KeystoreAlias = $ENV:ANDROID_KEY_ALIAS,
    [string] $GoogleMapKey = $NULL,
    [string] $NewArcGisKey300 = $NULL,
    [string] $dockerRegistry = $ENV:DOCKER_REGISTRY,
    [string] $releaseBranch = 'release', # Docker builds will push to release 
    [switch] $noDockerPush,
    [switch] $signapk ,
    [string] $apkFolder = "artifacts", # APK input folder for Docker and Azure packages
    [string] $runtime = "win-x64",
    [String] $nodeVersion = '22'
)

#region Bootstrap

if(Get-Command Set-BuildHeader -ErrorAction SilentlyContinue) {
    Set-BuildHeader {Write-Build 11 "##teamcity[blockOpened name='Task $($args[0])']" }
    Set-BuildFooter {Write-Build 11 "##teamcity[blockClosed name='Task $($args[0])']"}
}

# self invoke as build script
if ($MyInvocation.ScriptName -notlike '*Invoke-Build.ps1') {
    If (-not(Get-InstalledModule InvokeBuild -ErrorAction silentlycontinue)) {
        Install-Module InvokeBuild -Force
    }

    If (-not(Get-InstalledModule VsSetup -ErrorAction silentlycontinue)) {
        Install-Module VsSetup -Force
    }

    & "Invoke-Build" $Tasks $MyInvocation.MyCommand.Path @PSBoundParameters
    return
}

$RevisionId = $ENV:BUILD_VCS_NUMBER
if ($null -eq $RevisionId) {
    $RevisionId = (git rev-parse HEAD)
}

if ($null -ne $ENV:TEMP) {
    $tmp = $ENV:TEMP + "/.build"
}
else {
    # most likely we're not on Windows
    $tmp = [System.IO.Path]::GetTempPath() + ".build"
}

$gitBranch = $ENV:GIT_BRANCH
if($null -eq $gitBranch) {
    $gitBranch = (git branch --show-current)
}
$EscapedBranchName = $gitBranch -replace '([Kk][Pp]-?[\d]+)|_|\+'
$EscapedBranchName = $EscapedBranchName -replace '/|\\','-'
$EscapedBranchName = $EscapedBranchName -replace '^[^\d\w]+' # tab should not start with non numeric non word character
$EscapedBranchName = $EscapedBranchName.Substring(0, [System.Math]::Min($EscapedBranchName.Length, 128))

$isRelease = $gitBranch -eq $releaseBranch
$version = Get-Content ./src/.version
if ($isRelease) {
    $infoVersion = '{0} (build {1})' -f $version, $buildNumber 
}

if ($version.Split('.').Length -eq 2) {
    $version += ".0"
}
$version += "." + $buildNumber

if (-not $isRelease) {
    $infoVersion = $version + '-' + $EscapedBranchName
}

$output = "./artifacts"
New-Item -Type Directory $output -ErrorAction SilentlyContinue | Out-Null
$output = Resolve-Path $output

Enter-Build {
    Write-Build 10 "Version: $version"
    Write-Build 10 "InfoVersion: $infoVersion"
    
    try {
        Write-Build 10 "MsBuild: $(Resolve-MSBuild)"
    } catch {

    }
}

function Compress($folder, $dest) {
    if (Test-Path $dest) {
        Remove-Item $dest
    }

    [System.IO.Compression.ZipFile]::CreateFromDirectory($folder, $dest)
}

function Set-AndroidXmlResourceValue {
    [CmdletBinding()]
    param (  
        $project,
        [string] $keyName,
        [string] $keyValue,
        [string] $keyType = "string"
    )    

    $filePath = "$([System.IO.Path]::GetDirectoryName((Resolve-Path $project)))/Resources/Values/settings.xml"
    "Updating app resource key $keyName in $filePath" | Out-Host

    $doc = [System.Xml.Linq.XDocument]::Load($filePath);
    $resources = $doc.Element("resources");    
    $keyNode = $resources.Elements($keyType) | Where-Object { $_.Attribute("name").Value -eq $keyName}

    if($null -eq $keyNode) {
        $nameAttr = New-Object System.Xml.Linq.XAttribute ([System.Xml.Linq.XName] "name",  $keyName)
        $keyNode = New-OBject System.Xml.Linq.XElement ([System.Xml.Linq.XName] $keyType, $nameAttr)
        $resources.Add($keyNode)
        "Key $keyName was created in $filePath" | Out-Host
    }
    $keyNode.Value = $keyValue
    $doc.Save($filePath)
}

function Build-Docker($dockerfile, $tags, $arguments = @()) {
    $params = @('buildx', 'build'
        '--build-arg', "VERSION=$version", 
        "--build-arg", "INFO_VERSION=$infoVersion"
        "--build-arg", "APK_FILES=$apkFolder"
        "--build-arg", " NODE=$nodeVersion"
        "--file", $dockerfile
        "--iidfile", "$output\headquarters.id"
        "--label", "org.opencontainers.image.revision=$RevisionId"
        "--label", "org.opencontainers.image.version=$infoVersion"
        "--label", "org.opencontainers.image.url=https://github.com/surveysolutions/surveysolutions"
        "--label", "org.opencontainers.image.source=https://github.com/surveysolutions/surveysolutions"
        "--label", "org.opencontainers.image.vendor=Survey Solutions"
        "--label", "org.opencontainers.image.created=$(Get-Date -Format 'yyyy-MM-ddTHH:mm:ss')"
        #"--cache-from", "type=local,src=$tmp/docker"
        #"--cache-to", "type=local,dest=$tmp/docker"
        "--progress", "plain"
        if ($noDockerPush.IsPresent) {
            "--load"
        }
        else {
            "--push"
        }
        $tags | ForEach-Object {
            "--tag"
            $_
        }
        $arguments | ForEach-Object {
            $_
        }
        "."
    )

    $params -join ', ' | Out-Host
    exec { docker $params }
}

function Get-DockerTags($name, $registry = $dockerRegistry) {
    return @(
        if ($isRelease) {
            $v = [System.Version]::Parse($version)

            "$registry/$name`:$($v.Major).$($v.Minor)"
            "$registry/$name`:$($v.Major).$($v.Minor).$($v.Build)"
            "$registry/$name`:$($v.Major).$($v.Minor).$($v.Build).$($v.Revision)"
        }
        else {
            "$registry/$name`:$($EscapedBranchName)"
        }
    )
}

function Add-MultiArchArguments($arguments = @()) {
    # Multi-arch images can only be exported to a registry, not loaded into the
    # local docker daemon, so request both platforms only when pushing.
    if (-not $noDockerPush.IsPresent) {
        # The default 'docker' buildx driver does not support multi-platform
        # builds, so ensure a 'docker-container' driver builder exists and use it.
        $builderName = "surveysolutions-multiarch"
        $inspect = docker buildx inspect $builderName 2>$null | Out-String
        $builderExists = $LASTEXITCODE -eq 0
        if ($builderExists -and ($inspect -notmatch "Driver:\s*docker-container")) {
            # An existing builder using the default 'docker' driver cannot perform
            # multi-platform builds, so remove it and recreate with the right driver.
            exec { docker buildx rm $builderName } | Out-Host
            $builderExists = $false
        }
        if (-not $builderExists) {
            # Pipe to Out-Host so the builder name printed by 'buildx create'
            # is not captured into this function's return value.
            exec { docker buildx create --name $builderName --driver docker-container --bootstrap } | Out-Host
        }

        $arguments += @(
            "--builder", $builderName,
            "--platform", "linux/amd64,linux/arm64"
        )
    }

    return $arguments
}

function Invoke-Android($CapiProject, $apk, $withMaps, $appCenterKey) {
    # Set-Alias MSBuild (Resolve-MSBuild)
       
    Set-AndroidXmlResourceValue $CapiProject "com_crashlytics_android_active" "true" "bool"

    Set-AndroidXmlResourceValue $CapiProject "google_maps_api_key" $GoogleMapKey
    Set-AndroidXmlResourceValue $CapiProject "arcgisruntime_key_300" $NewArcGisKey300
    

    $keyStore = [System.IO.Path]::GetTempFileName()
    if ($signapk) {
        $keyStore = [System.IO.Path]::GetTempFileName()
        [System.IO.File]::WriteAllBytes($keyStore, [System.Convert]::FromBase64String($androidKeyStore))
    }

    $params = @(
        $CapiProject
        "/maxcpucount", "/restore"
        "/p:Configuration=Release", "/p:DebugSymbols=False"
        "/p:ExcludeGeneratedDebugSymbol=True"
        "/p:VersionCode=$buildNumber"
        "/p:ExcludeExtensions=$($withMaps -eq $False)"
        "/p:ApkOutputPath=$output/$apk"
        "/target:SignAndroidPackage;MoveApkFile"
        "/verbosity:Quiet"
        "/p:ApkOutputPath=$output/$apk"
        "/bl:$output/$apk.binlog"
        if ($signapk) {
            '/p:AndroidUseApkSigner=true'
            '/p:AndroidKeyStore=True'
            "/p:AndroidSigningKeyAlias=$KeystoreAlias"
            "/p:AndroidSigningKeyPass=$KeystorePassword"
            "/p:AndroidSigningKeyStore=$keyStore"
            "/p:AndroidSigningStorePass=$KeystorePassword"
        }
    )
    
    $params -join ', ' | Out-Host
    exec { dotnet publish $params }
}

#endregion
task frontend {
	"Starting frontend task" | Out-Host
	Write-Build 10 "Starting frontend task"
	
    $nodever = (node --version).replace("v", "").split(".")[0]
    
	$env:NODE_OPTIONS="--max-old-space-size=6144"
	
	try {
        Write-Build 10 "Calculating memory"
		$memoryUsed = node -e 'console.log(v8.getHeapStatistics().heap_size_limit/(1024*1024))'		
		Write-Build 10 "Memory: $memoryUsed"
    } 
	catch {}
    
	exec {
		node -e 'console.log(v8.getHeapStatistics().heap_size_limit/(1024*1024))'
	}	
	
    exec { 
        Set-Location $BuildRoot/src/UI/WB.UI.Frontend
        npm ci
        npm run build
    }

    $deps = npm list --all --json | ConvertFrom-Json

    function Walk-Deps($node) {
        if ($node.PSObject.Properties.Name -contains "dependencies") {
            foreach ($d in $node.dependencies.PSObject.Properties) {
                "$($d.Name)@$($d.Value.version)"
                Walk-Deps $d.Value
            }
        }
    }

    $list = Walk-Deps $deps | Sort-Object -Unique
    # $list | Out-File -FilePath deps.txt -Encoding utf8
    $list | ForEach-Object { Write-Host $_ }
    
	"Finishing frontend task" | Out-Host
}

task PackageHq frontend, {
	"Starting HQ build task" | Out-Host
    exec {
        dotnet publish @(
            "./src/UI/WB.UI.Headquarters.Core",
            "-c", "Release",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-o", "$tmp/hq",
            "--no-self-contained"
            if ($runtime) {
                "-r", $runtime
            }
        )
    }
    Compress $tmp/hq $output/WB.UI.Headquarters.zip
	"Finishing HQ build task" | Out-Host
}

task PublishEmbeddedExport {
    if(Test-Path ./src/UI/WB.UI.Headquarters.Core/Export.Service){
        Remove-Item ./src/UI/WB.UI.Headquarters.Core/Export.Service -Recurse -Force
    }    

    exec {
        dotnet publish @(
            "./src/Services/Export/WB.Services.Export.Host",
            "-c", "Release",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-o", "./src/UI/WB.UI.Headquarters.Core/Export.Service",
            "--no-self-contained"
            if ($runtime) {
                "-r", $runtime
            }
        )
    }
}

task PackageHqOffline frontend, PublishEmbeddedExport, {
    exec {
        dotnet publish @(
            "./src/UI/WB.UI.Headquarters.Core",
			"/p:AspNetCoreHostingModel=outofprocess",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-c", "Release",
            "-o", "$tmp/hq-offline",
            "--no-self-contained",
            "/p:IncludeAllContentForSelfExtract=true"
            if ($runtime) {
                "/p:PublishSingleFile=true",
                "-r", $runtime
            }
        )
    }

    New-Item -Type Directory $tmp/hq-prepare -ErrorAction SilentlyContinue | Out-Null
    if (Test-Path $tmp/hq-offline/WB.UI.Headquarters.exe) { # Windows target
        copy-item $tmp/hq-offline/WB.UI.Headquarters.exe $tmp/hq-prepare
    }
    elseif (Test-Path $tmp/hq-offline/WB.UI.Headquarters) {
        copy-item $tmp/hq-offline/WB.UI.Headquarters $tmp/hq-prepare
    }
    else {
        Write-Error "No executable was found"
    }
    copy-item $tmp/hq-offline/web.config $tmp/hq-prepare/Web.config
    copy-item $tmp/hq-offline/appsettings.ini $tmp/hq-prepare

    Compress $tmp/hq-prepare $output/WB.UI.Headquarters.Offline.zip
}

task PackageHqAzure frontend, PublishEmbeddedExport, {
    if ($runtime -ne 'win-x64') {
        throw 'PackageHqAzure requires the win-x64 runtime.'
    }

    $azurePublish = Join-Path $tmp 'hq-azure'
    if (Test-Path -LiteralPath $azurePublish) {
        Remove-Item -LiteralPath $azurePublish -Recurse -Force -ErrorAction Stop
    }

    exec {
        dotnet publish @(
            "./src/UI/WB.UI.Headquarters.Core",
            "-c", "Release",
            "-r", $runtime,
            "--no-self-contained",
            "-p:PublishSingleFile=false",
            "-p:AspNetCoreHostingModel=outofprocess",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-o", $azurePublish
        )
    }

    $clientPath = Join-Path $azurePublish 'Client'
    New-Item -Path $clientPath -ItemType Directory -Force -ErrorAction Stop | Out-Null
    foreach ($apk in 'WBCapi.apk', 'WBCapi.Ext.apk', 'Supervisor.apk') {
        Copy-Item -LiteralPath (Join-Path $apkFolder $apk) -Destination $clientPath -ErrorAction Stop
    }

    $settingsPath = Join-Path $azurePublish 'appsettings.ini'
    $settings = Get-Content -LiteralPath $settingsPath -Raw -ErrorAction Stop
    $settings.Replace('ClientApkPath=${ClientApkPath}', 'ClientApkPath=Client') |
        Set-Content -LiteralPath $settingsPath -NoNewline -ErrorAction Stop

    $webConfigPath = Join-Path $azurePublish 'web.config'
    $webConfig = [System.Xml.XmlDocument]::new()
    $webConfig.PreserveWhitespace = $true
    $webConfig.Load($webConfigPath)
    $extractSetting = $webConfig.SelectSingleNode('//aspNetCore/environmentVariables/environmentVariable[@name="DOTNET_BUNDLE_EXTRACT_BASE_DIR"]')
    if ($extractSetting) {
        [void] $extractSetting.ParentNode.RemoveChild($extractSetting)
        $webConfig.Save($webConfigPath)
    }

    Compress $azurePublish $output/WB.UI.Headquarters.Azure.zip
}

task PackageHqWindows PackageHqOffline, PackageHqAzure

task PackageExport {
    exec {
        dotnet publish @(
            "./src/Services/Export/WB.Services.Export.Host",
            "-c", "Release",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-o", "$tmp/export",
            "--no-self-contained"
            if ($runtime) {
                "-r", $runtime
            }
        )
    }
    Compress $tmp/export $output/WB.Services.Export.zip
}

task PackageWebTester frontend, {
    exec {
        dotnet publish @(
            "./src/UI/WB.UI.WebTester",
            "-c", "Release",
            "-p:Version=$VERSION",
            "-p:InformationalVersion=$infoVersion",
            "-o", "$tmp/webtester",
            "--no-self-contained"
            if ($runtime) {
                "-r", $runtime
            }    
        )
    }
    Compress $tmp/webtester $output/WB.UI.WebTester.zip
}

task PackageDesigner {
    
    @("$BuildRoot/src/UI/WB.UI.Designer") | ForEach-Object {
		exec {
			Set-Location $_
			npm i
			npm run build
		}
	}
    
    Set-location $BuildRoot
    dotnet publish ./src/UI/WB.UI.Designer `
        -c Release -r win-x64 --no-self-contained `
        -p:Version=$VERSION -p:InformationalVersion=$infoVersion `
        -p:SkipSpaBuild=True -o $tmp/Designer

    Compress $tmp/Designer $output/WB.UI.Designer.zip
}

task AndroidInterviewerWithMaps {
    if ($isRelease) {
        $appCenterKey = $ENV:APP_CENTER_INTERVIEWER_PROD
    }
    else {
        $appCenterKey = $ENV:APP_CENTER_INTERVIEWER_DEV
    }
    Invoke-Android "./src/UI/Interviewer/WB.UI.Interviewer/WB.UI.Interviewer.csproj" "WBCapi.Ext.apk" $true $appCenterKey
}

task AndroidInterviewer {
    if ($isRelease) {
        $appCenterKey = $ENV:APP_CENTER_INTERVIEWER_PROD
    }
    else {
        $appCenterKey = $ENV:APP_CENTER_INTERVIEWER_DEV
    }
    Invoke-Android "./src/UI/Interviewer/WB.UI.Interviewer/WB.UI.Interviewer.csproj" "WBCapi.apk" $false $appCenterKey
}

task AndroidSupervisor {
    if ($isRelease) {
        $appCenterKey = $ENV:APP_CENTER_SUPERVISOR_PROD
    }
    else {
        $appCenterKey = $ENV:APP_CENTER_SUPERVISOR_DEV
    }
    Invoke-Android "./src/UI/Supervisor/WB.UI.Supervisor/WB.UI.Supervisor.csproj" "Supervisor.apk" $true $appCenterKey
}

task DockerHq {
    $tags = Get-DockerTags "headquarters"
    $arguments = @() 

    if ($isRelease) {
        $tags += Get-DockerTags "surveysolutions" "surveysolutions"
        $tags += @("surveysolutions/surveysolutions:latest")
    }

    $arguments = Add-MultiArchArguments $arguments

    Build-Docker ./docker/Dockerfile.hq $tags $arguments
}

task DockerDesigner {
    $arguments = Add-MultiArchArguments
    Build-Docker ./docker/Dockerfile.designer (Get-DockerTags "designer") $arguments
}

task DockerWebTester {
    Build-Docker ./docker/Dockerfile.webtester (Get-DockerTags "webtester")
}

task Android AndroidInterviewer, AndroidInterviewerWithMaps, AndroidSupervisor
task Packages PackageHq, PackageExport, PackageWebTester, PackageHqOffline
task Docker DockerHq, DockerDesigner, DockerWebTester

task . {
    Set-Location $BuildRoot/src/UI/WB.UI.Designer
    npm ci
    npm run dev

    Set-Location $BuildRoot/src/UI/WB.UI.Frontend
    npm ci
    npm run dev
}
