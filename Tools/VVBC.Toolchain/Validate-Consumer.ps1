[CmdletBinding()]
# One clean consumer validates both scopes: the package as distributed, then the same project
# with the toolchain fixture added. The first Unity start imports the package, which compiles
# every program once; the validator verifies those programs instead of compiling them again.
param(
    [string]$UnityPath = 'C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe',
    [string]$VpmPath,
    [string]$TsukimiPackagePath,
    [string]$Python = 'python',
    [switch]$KeepOnSuccess
)
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$runRoot = Join-Path ([IO.Path]::GetTempPath()) ('VVBC-Consumer-' + [guid]::NewGuid().ToString('N'))
$runRoot = [IO.Path]::GetFullPath($runRoot)
if ($runRoot.StartsWith($repoRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Consumer must be outside the development repository.'
}
if (-not (Test-Path -LiteralPath $UnityPath -PathType Leaf)) { throw "Unity executable missing: $UnityPath" }
& $Python (Join-Path $PSScriptRoot 'toolchain.py') check
if ($LASTEXITCODE -ne 0) { throw 'Package static validation failed before creating consumer.' }
if (-not $TsukimiPackagePath) { $TsukimiPackagePath = Join-Path $repoRoot 'Packages/com.tsukimicode.udon-tools' }
New-Item -ItemType Directory -Path $runRoot | Out-Null
Set-Content -LiteralPath (Join-Path $runRoot '.vvbc-consumer-run') -Value 'package+fixture'
$vpmLog = Join-Path $runRoot 'vpm.log'
$reportRoot = Join-Path $PSScriptRoot ('.state/consumer/' + [IO.Path]::GetFileName($runRoot))

function Invoke-Vpm([string[]]$VpmArguments) {
    & $script:vpmExecutable @VpmArguments 2>&1 | Tee-Object -FilePath $script:vpmLog -Append | Write-Host
    if ($LASTEXITCODE -ne 0) { throw "VPM failed: $($VpmArguments -join ' ')" }
}

# Runs the validator in a batch Editor for the scope the project's request names, and returns its report.
function Invoke-Validation([string]$Scope) {
    $log = Join-Path $script:runRoot ($Scope + '-Editor.log')
    if ($log.Contains('"')) { throw 'Quote in path is unsupported.' }
    $result = Join-Path $script:project 'vvbc-validation-result.json'
    Remove-Item -LiteralPath $result -ErrorAction SilentlyContinue
    $arguments = @('-batchmode', '-quit', '-projectPath', ('"' + $script:project + '"'), '-logFile', ('"' + $log + '"'),
                   '-executeMethod', 'VVBC.Toolchain.ToolchainValidation.Run')
    $process = Start-Process -FilePath $script:UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(3600000)) { $process.Kill(); throw "Unity $Scope validation timed out after 60 minutes." }
    $process.Refresh()
    if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $result)) { throw "Unity $Scope validation failed (exit $($process.ExitCode)); see $log" }
    $report = Get-Content -LiteralPath $result -Raw | ConvertFrom-Json
    if (-not $report.success) { throw "Consumer $Scope validation failed: $($report.errors -join '; ')" }
    if ($report.scope -ne $Scope) { throw "Consumer validated scope '$($report.scope)', expected '$Scope'." }
    New-Item -ItemType Directory -Path $script:reportRoot -Force | Out-Null
    Copy-Item -LiteralPath $result -Destination (Join-Path $script:reportRoot ($Scope + '-validation-result.json'))
    Copy-Item -LiteralPath $log -Destination $script:reportRoot
    return $report
}

try {
    if ($VpmPath) { $vpmExecutable = [IO.Path]::GetFullPath($VpmPath) }
    else {
        $command = Get-Command vpm -ErrorAction SilentlyContinue
        if ($command) { $vpmExecutable = $command.Source }
        else {
            $cliRoot = Join-Path $runRoot 'cli'
            & dotnet tool install --tool-path $cliRoot vrchat.vpm.cli --version 0.1.28
            if ($LASTEXITCODE -ne 0) { throw 'Official VPM CLI installation failed.' }
            $vpmExecutable = Join-Path $cliRoot 'vpm.exe'
        }
    }
    Invoke-Vpm @('install', 'templates')
    # The unversioned templates follow the newest Unity; 'World 2022' stays on Unity 2022.3.
    # VPM CLI 0.1.28 resolves only the older template names, so pass the installed directory.
    $template = Join-Path $env:LOCALAPPDATA 'VRChatCreatorCompanion/VRCTemplates/World 2022'
    if (-not (Test-Path -LiteralPath (Join-Path $template 'ProjectSettings/ProjectVersion.txt'))) { throw "VPM template missing: $template" }
    Invoke-Vpm @('new', 'Consumer', $template, '-p', $runRoot)
    $candidates = @(@($runRoot, (Join-Path $runRoot 'Consumer')) | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'ProjectSettings/ProjectVersion.txt') })
    if (@($candidates).Count -ne 1) { throw "Cannot identify newly-created Unity project under $runRoot" }
    $project = [IO.Path]::GetFullPath($candidates[0])
    $projectVersion = Get-Content -LiteralPath (Join-Path $project 'ProjectSettings/ProjectVersion.txt') -Raw
    if ($projectVersion -notmatch '(?m)^m_EditorVersion: 2022\.3\.22f1\s*$') { throw 'VPM template is not a Unity 2022.3.22f1 project.' }
    if (-not ($project -eq $runRoot -or $project.StartsWith($runRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase))) {
        throw 'Resolved consumer path escaped run directory.'
    }
    Invoke-Vpm @('add', 'package', 'com.vrchat.worlds@3.10.6', '-p', $project)
    # VPM CLI 0.1.28 logs "Could not get match" but returns 0 for a local path.
    # Install Worlds through VPM. Reference the licensed local Tsukimi install explicitly;
    # no compiler binaries are copied, and this does not prove VPM feed resolution.
    $worlds = Get-Content -LiteralPath (Join-Path $project 'Packages/com.vrchat.worlds/package.json') -Raw | ConvertFrom-Json
    if ($worlds.version -ne '3.10.6') { throw 'VPM did not install the pinned Worlds SDK.' }
    # The UI theme is a formal VPM dependency of core, resolved from its author's official listing.
    $vrcuiRepository = 'https://kurone-kito.github.io/vpm/index.json'
    $repositories = (& $script:vpmExecutable list repos 2>&1) -join "`n"
    if ($repositories -notmatch [regex]::Escape('black.kit.vpm-catalog')) { Invoke-Vpm @('add', 'repo', $vrcuiRepository) }
    # Core uses the icons directly as well, so they are pinned before the theme that also needs them.
    Invoke-Vpm @('add', 'package', 'black.kit.launchpadicons@0.14.1', '-p', $project)
    Invoke-Vpm @('add', 'package', 'black.kit.vrcui@0.14.2', '-p', $project)
    $vrcui = Get-Content -LiteralPath (Join-Path $project 'Packages/black.kit.vrcui/package.json') -Raw | ConvertFrom-Json
    if ($vrcui.version -ne '0.14.2') { throw 'VPM did not install the pinned black.kit.vrcui.' }
    $icons = Get-Content -LiteralPath (Join-Path $project 'Packages/black.kit.launchpadicons/package.json') -Raw | ConvertFrom-Json
    if ($icons.version -ne '0.14.1') { throw 'VPM did not install the pinned black.kit.launchpadicons.' }
    & $Python (Join-Path $PSScriptRoot 'toolchain.py') consumer-prepare --project $project --scope package --tsukimi-package $TsukimiPackagePath
    if ($LASTEXITCODE -ne 0) { throw 'Consumer validation setup failed.' }
    $bootstrapLog = Join-Path $runRoot 'Bootstrap-Editor.log'
    # Start-Process joins arguments on Windows: quote path arguments explicitly.
    foreach ($path in @($project, $bootstrapLog)) { if ($path.Contains('"')) { throw 'Quote in path is unsupported.' } }
    # SDK initialization creates utility scripts after initial compilation. Finish
    # that import in a separate Editor process before validating T# programs.
    $bootstrapArguments = @('-batchmode', '-quit', '-projectPath', ('"' + $project + '"'),
                            '-logFile', ('"' + $bootstrapLog + '"'))
    $bootstrap = Start-Process -FilePath $UnityPath -ArgumentList $bootstrapArguments -WindowStyle Hidden -PassThru
    if (-not $bootstrap.WaitForExit(3600000)) { $bootstrap.Kill(); throw 'Unity bootstrap import timed out after 60 minutes.' }
    $bootstrap.Refresh()
    if ($bootstrap.ExitCode -ne 0) { throw "Unity bootstrap import failed; see $bootstrapLog" }
    $package = Invoke-Validation 'package'
    # The fixture joins the validated project, so only it and the programs that see it compile now.
    & $Python (Join-Path $PSScriptRoot 'toolchain.py') consumer-fixture --project $project
    if ($LASTEXITCODE -ne 0) { throw 'Consumer fixture setup failed.' }
    $fixture = Invoke-Validation 'fixture'
    if ($fixture.programEntries -le $package.programEntries) { throw 'Fixture validation found no program beyond the package scope.' }
    Copy-Item -LiteralPath $vpmLog -Destination $reportRoot
    Copy-Item -LiteralPath $bootstrapLog -Destination $reportRoot
    foreach ($report in @($package, $fixture)) {
        Write-Host "PASS $($report.scope) clean consumer: $($report.udonPrograms) / $($report.programEntries) Udon programs ($($report.compiled) compiled by the validator, $($report.reused) verified from the import). Reports: $reportRoot"
    }
    if (-not $KeepOnSuccess) {
        # Only delete the unique directory created by this invocation, after the Editor exited.
        $resolvedRun = (Resolve-Path -LiteralPath $runRoot).Path
        $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        if (-not $resolvedRun.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
            -not (Test-Path -LiteralPath (Join-Path $resolvedRun '.vvbc-consumer-run'))) { throw 'Cleanup path check failed.' }
        Remove-Item -LiteralPath $resolvedRun -Recurse -Force
    }
} catch {
    Write-Error "Consumer validation failed. Development project/package unchanged by this runner. Logs and project retained: $runRoot`n$_"
    exit 1
}
