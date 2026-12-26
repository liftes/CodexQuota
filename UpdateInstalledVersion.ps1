[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateNotNullOrEmpty()][string]$Destination,
    [switch]$Launch,
    [string]$Diagnostics
)
$ErrorActionPreference = 'Stop'
$sourceRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$targetRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination).TrimEnd('\')
if ($sourceRoot -eq $targetRoot) { throw 'Updater must run from the new package, outside the installed project.' }
$targetExecutable = Join-Path $targetRoot 'Release\CodexQuota.exe'
$sourceExecutable = Join-Path $sourceRoot 'Release\CodexQuota.exe'
if (-not (Test-Path -LiteralPath (Join-Path $targetRoot 'CodexQuota.csproj') -PathType Leaf) -or -not (Test-Path -LiteralPath $targetExecutable -PathType Leaf)) {
    throw 'Installed CodexQuota project was not found.'
}
$packageVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($sourceExecutable).FileVersion
$runId = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$backupRoot = Join-Path $targetRoot ('_Backups\' + $packageVersion + '-' + $runId)
$logPath = Join-Path ([IO.Path]::GetTempPath()) ('CodexQuota-update-' + $runId + '.log')
function WriteUpdateLog([string]$Message) {
    $line_ = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') + ' ' + $Message
    Write-Host $line_
    try { Add-Content -LiteralPath $logPath -Value $line_ -Encoding UTF8 } catch { Write-Warning ('Could not write update log: ' + $_.Exception.Message) }
}
function EnsureDirectory([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }
}
function GetFileHashValue([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256 -ErrorAction Stop).Hash
}
function CopyVerified([string]$Source, [string]$Target, [string]$ExpectedHash) {
    EnsureDirectory ([IO.Path]::GetDirectoryName($Target))
    for ($attempt_ = 1; $attempt_ -le 5; $attempt_++) {
        try {
            # Copy-Item can race an executable's final handle close or a cloud sync filter.
            Copy-Item -LiteralPath $Source -Destination $Target -Force -ErrorAction Stop
            if ((GetFileHashValue $Target) -ne $ExpectedHash) { throw 'SHA256 verification failed.' }
            return
        } catch {
            if ($attempt_ -eq 5) { throw "Copy failed: '$Source' -> '$Target': $($_.Exception.Message)" }
            WriteUpdateLog "Retry $attempt_/5: '$Target': $($_.Exception.Message)"
            Start-Sleep -Milliseconds (250 * $attempt_)
        }
    }
}
function StopInstalledProcess {
    foreach ($process_ in @(Get-Process -Name 'CodexQuota' -ErrorAction SilentlyContinue)) {
        try {
            $path_ = $process_.Path
            if (-not $path_ -or -not [string]::Equals([IO.Path]::GetFullPath($path_), $targetExecutable, [StringComparison]::OrdinalIgnoreCase)) { continue }
            WriteUpdateLog "Stopping installed process PID $($process_.Id)."
            if ($process_.HasExited) { continue }
            $null = $process_.CloseMainWindow()
            if (-not $process_.WaitForExit(1500)) {
                if (-not $process_.HasExited) {
                    try { $process_.Kill() } catch { if (-not $process_.HasExited) { throw } }
                }
                if (-not $process_.WaitForExit(10000)) { throw "Process PID $($process_.Id) did not exit." }
            }
            # WaitForExit confirms the OS has finished terminating the actual process.
            WriteUpdateLog "Process PID $($process_.Id) exited."
        } finally { $process_.Dispose() }
    }
}
function StartInstalledProcess([bool]$EnableDiagnostics) {
    if ($EnableDiagnostics -and $Diagnostics) {
        $diagnosticsPath_ = [IO.Path]::GetFullPath($Diagnostics)
        Start-Process -FilePath $targetExecutable -ArgumentList '--diagnostics', ('"' + $diagnosticsPath_ + '"') -WindowStyle Hidden
        WriteUpdateLog "Performance samples: $diagnosticsPath_"
    } else {
        Start-Process -FilePath $targetExecutable -WindowStyle Hidden
    }
}
WriteUpdateLog "Updating CodexQuota to $packageVersion"
WriteUpdateLog "Destination: $targetRoot"
WriteUpdateLog "Log: $logPath"
$topFiles = @('Build.ps1','App.config','app.manifest','CodexQuota.csproj','CopyToRequestedFolder.ps1','InstallToRequestedFolder.cmd','UpdateInstalledVersion.ps1','UpdateInstalledVersion.cmd','Install.ps1','Package.ps1','README.md','VALIDATION.md','.gitignore')
foreach ($optionalFile in @('.gitattributes','CHANGELOG.md','CONTRIBUTING.md','SECURITY.md','LICENSE')) {
    if (Test-Path -LiteralPath (Join-Path $sourceRoot $optionalFile) -PathType Leaf) { $topFiles += $optionalFile }
}
$relativeFiles = [System.Collections.Generic.List[string]]::new()
foreach ($topFile in $topFiles) { $relativeFiles.Add($topFile) }
foreach ($directory in @('src','tests','Release','assets','docs','.github')) {
    $directoryPath = Join-Path $sourceRoot $directory
    if (-not (Test-Path -LiteralPath $directoryPath -PathType Container)) { continue }
    foreach ($sourceFile in Get-ChildItem -LiteralPath $directoryPath -File -Recurse) {
        if ($directory -eq 'tests' -and $sourceFile.Extension -ne '.cs') { continue }
        if ($directory -eq 'Release' -and $sourceFile.Name -notin @('CodexQuota.exe','CodexQuota.exe.config')) { continue }
        $relativeFiles.Add($sourceFile.FullName.Substring($sourceRoot.Length + 1))
    }
}
$changes = [System.Collections.Generic.List[object]]::new()
$attempted = [System.Collections.Generic.List[object]]::new()
$phase = 'preflight'
$currentFile = ''
$processStopStarted = $false
try {
    foreach ($relativeFile in $relativeFiles) {
        $currentFile = $relativeFile
        $sourceFilePath = Join-Path $sourceRoot $relativeFile
        $targetFilePath = [IO.Path]::GetFullPath((Join-Path $targetRoot $relativeFile))
        if (-not $targetFilePath.StartsWith($targetRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Destination escaped the project directory.' }
        if (-not (Test-Path -LiteralPath $sourceFilePath -PathType Leaf)) { throw "Package file missing: $relativeFile" }
        $sourceHash = GetFileHashValue $sourceFilePath
        $exists = Test-Path -LiteralPath $targetFilePath -PathType Leaf
        $oldHash = $null
        if ($exists) {
            $oldHash = GetFileHashValue $targetFilePath
            if ($oldHash -eq $sourceHash) { continue }
        } elseif (Test-Path -LiteralPath $targetFilePath) { throw "Destination is not a file: $targetFilePath" }
        $changes.Add([pscustomobject]@{
            Relative = $relativeFile
            Source = $sourceFilePath
            Target = $targetFilePath
            Backup = (Join-Path $backupRoot $relativeFile)
            NewHash = $sourceHash
            OldHash = $oldHash
            Exists = $exists
        })
    }
    WriteUpdateLog "Changed files: $($changes.Count) / $($relativeFiles.Count)"
    # Only files that differ are backed up and overwritten. Never touch account or WebView2 settings.
    $phase = 'backup'
    foreach ($change in $changes) {
        $currentFile = $change.Relative
        if ($change.Exists) { CopyVerified $change.Target $change.Backup $change.OldHash }
    }
    if ($changes.Count -gt 0 -or $Launch) {
        $phase = 'stop process'
        $currentFile = 'Release\CodexQuota.exe'
        $processStopStarted = $true
        StopInstalledProcess
    }
    $phase = 'apply'
    # Executable is installed last, after source/docs/config, so failed early updates leave it untouched.
    foreach ($change in @($changes | Sort-Object { if ($_.Target -eq $targetExecutable) { 1 } else { 0 } })) {
        $currentFile = $change.Relative
        WriteUpdateLog "Applying: $currentFile"
        $attempted.Add($change)
        CopyVerified $change.Source $change.Target $change.NewHash
    }
    $phase = 'verify'
    $currentFile = 'Release\CodexQuota.exe'
    if ((GetFileHashValue $targetExecutable) -ne (GetFileHashValue $sourceExecutable)) { throw 'Installed executable SHA256 does not match package.' }
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo($targetExecutable).FileVersion -ne $packageVersion) { throw 'Installed executable version does not match package.' }
} catch {
    $failure = $_
    WriteUpdateLog "ERROR [$phase] '$currentFile': $($failure.Exception.Message)"
    WriteUpdateLog "Error ID: $($failure.FullyQualifiedErrorId)"
    $rollbackErrors = [System.Collections.Generic.List[string]]::new()
    for ($index_ = $attempted.Count - 1; $index_ -ge 0; $index_--) {
        $change = $attempted[$index_]
        try {
            if ($change.Exists) {
                # A failed copy may have left the old file intact. Do not rewrite it if already restored.
                if ((Test-Path -LiteralPath $change.Target -PathType Leaf) -and (GetFileHashValue $change.Target) -eq $change.OldHash) { continue }
                CopyVerified $change.Backup $change.Target $change.OldHash
            } elseif (Test-Path -LiteralPath $change.Target -PathType Leaf) {
                Remove-Item -LiteralPath $change.Target -Force -ErrorAction Stop
            }
        } catch { $rollbackErrors.Add("$($change.Relative): $($_.Exception.Message)") }
    }
    if ($rollbackErrors.Count -gt 0) {
        foreach ($rollbackError in $rollbackErrors) { WriteUpdateLog "ROLLBACK ERROR: $rollbackError" }
        throw "Update failed at '$currentFile' ($phase). Rollback incomplete. Backup: $backupRoot. Log: $logPath. Original error: $($failure.Exception.Message)"
    }
    WriteUpdateLog 'Previous files preserved or restored.'
    if ($Launch -and $processStopStarted) {
        try { StartInstalledProcess $false } catch { WriteUpdateLog "Could not restart old executable: $($_.Exception.Message)" }
    }
    throw "Update failed at '$currentFile' ($phase). Previous files preserved or restored. Log: $logPath. Original error: $($failure.Exception.Message)"
}
WriteUpdateLog "Updated CodexQuota to $packageVersion"
if (Test-Path -LiteralPath $backupRoot -PathType Container) { WriteUpdateLog "Previous files: $backupRoot" }
WriteUpdateLog 'Existing account, position offsets and other saved settings are preserved.'
if ($Launch) {
    try { StartInstalledProcess $true } catch {
        WriteUpdateLog "Installed successfully, but launch failed: $($_.Exception.Message)"
        throw "Version $packageVersion was installed. Start '$targetExecutable' manually. Log: $logPath"
    }
}