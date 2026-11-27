<#
.SYNOPSIS
  Static checks of a built Chrome URL Router MSI (v0.7, docs/installation.md). Reads the MSI tables through the Windows
  Installer COM API; installs nothing, writes nothing outside the console.

.DESCRIPTION
  Lifecycle: UpgradeCode, version, ProductCode, per-user without elevation, x64, no per-machine (launch condition),
  major upgrade early in the transaction (RemoveExistingProducts right after InstallInitialize), downgrade detection.
  Payload: exactly the staged files (same relative paths and sizes) under %LOCALAPPDATA%\Programs\Chrome URL Router,
  no PDBs and no user data (config, settings, seed, Windows integration state, history, icons, shortcuts, *.dat).
  Components: HKCU registry key paths, every folder removed on uninstall. Nothing else: no services, no autostart.
  Custom actions (M3, M4): exactly the agreed allowlist, the package self-test, legacy-check and init-config of the
  installed EXE through WixQuietExec (Util extension, native x64) and the SetProperty actions carrying their command
  lines (switch names read from src/Router.Windows/Routing/CommandLine.cs). Deferred, impersonating the installing
  user, return checked, no rollback or commit actions; self-test and legacy-check after InstallFiles and before
  shortcuts and registry, init-config right before InstallFinalize; only
  in InstallExecuteSequence, condition NOT (REMOVE~="ALL"). The condition is evaluated in a Windows Installer session
  opened on the package without installing (OpenPackage, machine state ignored, no action run) for clean install,
  major upgrade, repair, uninstall and the removal of the old version inside a major upgrade.
  UI (M5): standard WiX dialogs without license, folder, feature or scope pages; RouterExitDlg as the final dialog;
  the default browser is only read (four HKCU RegLocator rows: UserChoice and UserChoiceLatest of http and https);
  the UI adds only three property-setting actions right after AppSearch and the "Open Default Apps" action, which no
  sequence schedules: only the Finish button of RouterExitDlg starts it, so basic UI and silent mode never run it.
  The texts of RouterExitDlg are evaluated in a session for install, upgrade, repair, removal (with every default
  browser state) and an administrative image. Per-user installation and the execute-sequence checks stay as above.
  Registration (M2): the Registry table holds exactly the HTTP/HTTPS registration of the v0.3.1 installer and
  Deploy-Router (names read from src/Router.Windows/LegacyInstallLayout.cs, the compatibility contract) plus the
  installer's own bookkeeping values; nothing under UserChoice. One non-advertised Start menu shortcut
  "Chrome URL Router - Settings" with --settings and no AppUserModelID.
  Public release readiness: scan the staged files and the MSI for the current user name, the profile path, rule
  domains from the local config.json and the entries of an optional local denylist file. Only counts are printed,
  never the values.

.PARAMETER DenylistPath
  Local file with one forbidden string per line (empty lines and lines starting with # are ignored), compared
  ignoring case in UTF-8/Latin-1 and UTF-16 form. Keep it outside the repository; its entries are never printed.

.PARAMETER NoUserConfigCheck
  Skip the local config lookup and rule domain scan.

.PARAMETER NoHostIdentityCheck
  Skip using the current user name and profile path as search patterns.

.EXAMPLE
  pwsh -File tools\Test-Msi.ps1 -MsiPath artifacts\msi\ShiftGate-0.8.0-alpha.1-x64.msi -StageDir artifacts\msi-stage
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$MsiPath,
    [Parameter(Mandatory)] [string]$StageDir,
    [string]$ExpectedVersion,
    [string]$ExpectedProductCode,
    [string]$DenylistPath,
    [switch]$NoUserConfigCheck,
    [switch]$NoHostIdentityCheck
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$UpgradeCode = '{5CB3617A-1E14-4FEF-BE8C-4416C3805A02}'
$BookkeepingKeys = @('Software\ChromeURLRouter\Installer', 'Software\ChromeURLRouter\Installer\Components')
$ForbiddenFiles = @('config.json', 'settings.json', 'seed.json', 'windows-integration.json')
$ForbiddenFolders = @('history', 'icons', 'shortcuts')

$script:failures = 0
$script:passed = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:passed++; Write-Host "  PASS  $name" }
    else { $script:failures++; Write-Host "  FAIL  $name $detail" }
}

$msi = (Resolve-Path -LiteralPath $MsiPath).Path
$stage = (Resolve-Path -LiteralPath $StageDir).Path.TrimEnd('\')
$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $installer.OpenDatabase($msi, 0)

# Returns the rows as one List (not unrolled): assign it to a variable before piping.
function Get-Rows([string]$sql, [int]$columns) {
    $rows = [System.Collections.Generic.List[object[]]]::new()
    try { $view = $database.OpenView($sql) } catch { return , $rows }   # table absent
    [void]$view.Execute()
    while ($null -ne ($record = $view.Fetch())) {
        $values = [object[]]::new($columns)
        for ($i = 1; $i -le $columns; $i++) { $values[$i - 1] = $record.StringData($i) }
        $rows.Add($values)
    }
    [void]$view.Close()
    return , $rows
}
function Get-Property([string]$name) {
    $rows = Get-Rows "SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = '$name'" 1
    if ($rows.Count -eq 0) { return $null }
    return $rows[0][0]
}
function Get-LongName([string]$value) {
    $target = ($value -split ':')[0]
    $parts = $target -split '\|'
    return $parts[$parts.Count - 1]
}

Write-Host "Test-Msi $([IO.Path]::GetFileName($msi))"

# Lifecycle
$summary = $database.SummaryInformation(0)
$wordCount = [int]$summary.Property(15)
$template = [string]$summary.Property(7)
Check 'per-user package without elevation (Word Count bit 3)' (($wordCount -band 8) -ne 0)
Check 'x64 package' ($template -like 'x64;*') $template
Check 'UpgradeCode is the product line constant' ((Get-Property 'UpgradeCode') -eq $UpgradeCode)
if ($ExpectedVersion) { Check 'ProductVersion' ((Get-Property 'ProductVersion') -eq $ExpectedVersion) }
if ($ExpectedProductCode) { Check 'ProductCode' ((Get-Property 'ProductCode') -eq $ExpectedProductCode) }
Check 'ProductName is the public brand ShiftGate' ((Get-Property 'ProductName') -eq 'ShiftGate')
Check 'Manufacturer' ((Get-Property 'Manufacturer') -eq 'Anatolii Timofieiev')
Check 'no ALLUSERS property (per-user)' ($null -eq (Get-Property 'ALLUSERS'))
Check 'ARPNOMODIFY' ((Get-Property 'ARPNOMODIFY') -eq '1')
Check 'ARP icon' ($null -ne (Get-Property 'ARPPRODUCTICON'))
$launch = Get-Rows 'SELECT `Condition` FROM `LaunchCondition`' 1
Check 'launch condition refuses per-machine installation' (@($launch | Where-Object { $_[0] -eq 'NOT ALLUSERS' }).Count -eq 1)

$version = Get-Property 'ProductVersion'
$upgrade = Get-Rows 'SELECT `UpgradeCode`, `VersionMin`, `VersionMax`, `Attributes`, `ActionProperty` FROM `Upgrade`' 5
$older = @($upgrade | Where-Object { $_[0] -eq $UpgradeCode -and $_[2] -eq $version -and (([int]$_[3]) -band 2) -eq 0 -and (([int]$_[3]) -band 0x200) -eq 0 })
$newer = @($upgrade | Where-Object { $_[0] -eq $UpgradeCode -and $_[1] -eq $version -and (([int]$_[3]) -band 2) -ne 0 -and $_[4] -eq 'WIX_DOWNGRADE_DETECTED' })
Check 'major upgrade removes older versions (same version not included)' ($older.Count -eq 1)
Check 'newer version is detected (downgrade refused)' ($newer.Count -eq 1)
$sequence = @{}
foreach ($row in (Get-Rows 'SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`' 2).ToArray()) { $sequence[$row[0]] = [int]$row[1] }
$afterInit = @($sequence.GetEnumerator() | Where-Object { $_.Value -gt $sequence['InstallInitialize'] } | Sort-Object Value | Select-Object -First 1)
Check 'RemoveExistingProducts right after InstallInitialize (transactional rollback)' ($sequence.ContainsKey('RemoveExistingProducts') -and $afterInit.Count -eq 1 -and $afterInit[0].Key -eq 'RemoveExistingProducts')
Check 'launch condition refuses a downgrade' (@($launch | Where-Object { $_[0] -eq 'NOT WIX_DOWNGRADE_DETECTED' }).Count -eq 1)
$RollbackCondition = 'Installed OR NOT (RollbackDisabled OR DISABLEROLLBACK) OR NOT (WIX_UPGRADE_DETECTED OR ROUTER_PREVIOUS_HANDLER)'
Check 'launch condition refuses an upgrade or takeover without rollback (M6)' (@($launch | Where-Object { $_[0] -eq $RollbackCondition }).Count -eq 1)

# Directories
$directories = @{}
foreach ($row in (Get-Rows 'SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`' 3).ToArray()) { $directories[$row[0]] = $row }
$install = $directories['INSTALLFOLDER']
Check 'INSTALLFOLDER is LocalAppDataFolder\Programs\Chrome URL Router' (
    $null -ne $install -and (Get-LongName $install[2]) -eq 'Chrome URL Router' -and
    (Get-LongName $directories[$install[1]][2]) -eq 'Programs' -and $directories[$install[1]][1] -eq 'LocalAppDataFolder')
function Get-RelativeDirectory([string]$id) {
    if ($id -eq 'INSTALLFOLDER') { return '' }
    $row = $directories[$id]
    if ($null -eq $row) { return $null }
    $parent = Get-RelativeDirectory $row[1]
    if ($null -eq $parent) { return $null }
    $name = Get-LongName $row[2]
    if ($parent -eq '') { return $name } else { return "$parent\$name" }
}

# Payload
$components = @{}
foreach ($row in (Get-Rows 'SELECT `Component`, `Directory_`, `KeyPath`, `Attributes` FROM `Component`' 4).ToArray()) { $components[$row[0]] = $row }
$msiFiles = @{}
foreach ($row in (Get-Rows 'SELECT `File`, `Component_`, `FileName`, `FileSize` FROM `File`' 4).ToArray()) {
    $folder = Get-RelativeDirectory $components[$row[1]][1]
    $name = Get-LongName $row[2]
    $relative = if ($folder) { "$folder\$name" } else { $name }
    $msiFiles[$relative.ToLowerInvariant()] = [long]$row[3]
}
$staged = @{}
foreach ($file in Get-ChildItem -LiteralPath $stage -Recurse -File) { $staged[$file.FullName.Substring($stage.Length + 1).ToLowerInvariant()] = $file.Length }
$missing = @($staged.Keys | Where-Object { -not $msiFiles.ContainsKey($_) })
$extra = @($msiFiles.Keys | Where-Object { -not $staged.ContainsKey($_) })
$sizeMismatch = @($staged.Keys | Where-Object { $msiFiles.ContainsKey($_) -and $msiFiles[$_] -ne $staged[$_] })
Check "payload is exactly the staged files ($($staged.Count))" ($missing.Count -eq 0 -and $extra.Count -eq 0 -and $sizeMismatch.Count -eq 0) "missing $($missing.Count), extra $($extra.Count), size $($sizeMismatch.Count)"
Check 'ChromeURLRouter.exe at the install folder root' ($msiFiles.ContainsKey('chromeurlrouter.exe'))
Check 'LICENSE.txt and THIRD_PARTY_NOTICES.txt installed next to it' ($msiFiles.ContainsKey('license.txt') -and $msiFiles.ContainsKey('third_party_notices.txt'))
$badFiles = @($msiFiles.Keys | Where-Object { $leaf = Split-Path $_ -Leaf; $ForbiddenFiles -contains $leaf -or $leaf -like '*.pdb' -or $leaf -like '*.dat' })
$badFolders = @($msiFiles.Keys | Where-Object { @(($_ -split '\\') | Select-Object -SkipLast 1 | Where-Object { $ForbiddenFolders -contains $_ }).Count -gt 0 })
Check 'no PDBs and no user data files' ($badFiles.Count -eq 0) "$($badFiles.Count) found"
Check 'no history, icons or shortcuts folders' ($badFolders.Count -eq 0) "$($badFolders.Count) found"

# Components and registry
$registry = @{}
foreach ($row in (Get-Rows 'SELECT `Registry`, `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`' 6).ToArray()) { $registry[$row[0]] = $row }
$badKeyPaths = @($components.Values | Where-Object { $r = $registry[$_[2]]; $null -eq $r -or $r[1] -ne '1' })
Check 'every component has an HKCU registry key path' ($badKeyPaths.Count -eq 0) "$($badKeyPaths.Count) components"
$removeFolders = @{}
foreach ($row in (Get-Rows 'SELECT `FileKey`, `Component_`, `FileName`, `DirProperty`, `InstallMode` FROM `RemoveFile`' 5).ToArray()) {
    # An empty FileName removes the directory when empty. InstallMode 2 is uninstall only.
    if ([string]::IsNullOrEmpty($row[2]) -and $row[4] -eq '2') { $removeFolders[$row[3]] = $true }
}
$installDirectories = @($directories.Keys | Where-Object { $null -ne (Get-RelativeDirectory $_) })
$notRemoved = @($installDirectories + 'LocalProgramsFolder' | Where-Object { -not $removeFolders.ContainsKey($_) })
Check 'every installed folder is removed on uninstall' ($notRemoved.Count -eq 0) "$($notRemoved.Count) folders"
# Registration contract (LegacyInstallLayout.cs)
$layoutSource = Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Router.Windows\LegacyInstallLayout.cs') -Raw
function Get-LayoutConstant([string]$name) {
    if ($layoutSource -notmatch "const string $name = @?`"([^`"]*)`"") { throw "LegacyInstallLayout.$name not found." }
    return $Matches[1]
}
$progId = Get-LayoutConstant 'ProgId'
$progIdKey = 'Software\Classes\' + $progId
$clientKey = (Get-LayoutConstant 'StartMenuInternetKey') -replace '\\', '\'
$appName = Get-LayoutConstant 'RegisteredApplicationName'
$exeName = Get-LayoutConstant 'ExecutableName'
$legacyShortcutName = Get-LayoutConstant 'SettingsShortcutName'
# Public display names (ShiftGate, 26.11.2026); key names, ProgID and the RegisteredApplications value name stay the
# legacy contract above.
$displayName = 'ShiftGate'
$shortcutName = 'ShiftGate.lnk'
$exe = "[INSTALLFOLDER]$exeName"
$icon = "`"$exe`",0"
$expectedRegistry = @(
    "$progIdKey||$displayName HTTP/HTTPS",
    "$progIdKey|URL Protocol|",
    "$progIdKey\DefaultIcon||$icon",
    "$progIdKey\shell\open\command||`"$exe`" `"%1`"",
    "$clientKey||$displayName",
    "$clientKey\DefaultIcon||$icon",
    "$clientKey\shell\open\command||`"$exe`"",
    "$clientKey\Capabilities|ApplicationName|$displayName",
    "$clientKey\Capabilities|ApplicationDescription|Browser & profile selector. Routes links to the right browser profile.",
    "$clientKey\Capabilities|ApplicationIcon|$icon",
    "$clientKey\Capabilities\Startmenu|StartMenuInternet|$(Split-Path $clientKey -Leaf)",
    "$clientKey\Capabilities\URLAssociations|http|$progId",
    "$clientKey\Capabilities\URLAssociations|https|$progId",
    "Software\RegisteredApplications|$appName|$clientKey\Capabilities"
) | Sort-Object
$actualRegistry = @($registry.Values | Where-Object { $BookkeepingKeys -notcontains $_[2] } | ForEach-Object { "$($_[2])|$($_[3])|$($_[4])" }) | Sort-Object
$notHkcu = @($registry.Values | Where-Object { $_[1] -ne '1' })
Check 'all registry values in HKCU' ($notHkcu.Count -eq 0) "$($notHkcu.Count) rows"
$registryDiff = @(Compare-Object $expectedRegistry $actualRegistry)
Check "registration equals the v0.3.1 and Deploy-Router contract ($($expectedRegistry.Count) values)" ($registryDiff.Count -eq 0) "$($registryDiff.Count) differences"
Check 'nothing under UserChoice or FileExts' (@($registry.Values | Where-Object { $_[2] -match 'UserChoice|FileExts' }).Count -eq 0)
Check 'registration values belong to one component' (@($registry.Values | Where-Object { $BookkeepingKeys -notcontains $_[2] } | ForEach-Object { $_[5] } | Sort-Object -Unique).Count -eq 1)
Check 'no services' ((Get-Rows 'SELECT `ServiceInstall` FROM `ServiceInstall`' 1).Count -eq 0 -and (Get-Rows 'SELECT `ServiceControl` FROM `ServiceControl`' 1).Count -eq 0)
$autostart = @($registry.Values | Where-Object { $_[2] -match '\\CurrentVersion\\Run' })
Check 'no autostart entries' ($autostart.Count -eq 0)

# Custom actions (M3, M4): exact allowlist
$commandSource = Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Router.Windows\Routing\CommandLine.cs') -Raw
function Get-Switch([string]$name) {
    if ($commandSource -notmatch "const string $name = `"([^`"]*)`"") { throw "CommandLine.$name not found." }
    return $Matches[1]
}
$Deferred = 0x400; $NoImpersonate = 0x800; $Continue = 0x40; $Async = 0x80; $Rollback = 0x100; $Commit = 0x200
$QuietExec = @{ Source = 'Wix4UtilCA_X64'; Target = 'WixQuietExec'; Type = 1 + $Deferred }
$Condition = 'NOT (REMOVE~="ALL")'
$agreed = [ordered]@{
    RouterPackageSelfTest = Get-Switch 'PackageSelfTestSwitch'
    RouterLegacyCheck = Get-Switch 'LegacyCheckSwitch'
    RouterInitConfig = Get-Switch 'InitConfigSwitch'
}
$expectedActions = @(foreach ($id in $agreed.Keys) {
    "Set$id|51|$id|`"$exe`" $($agreed[$id])|"
    "$id|$($QuietExec.Type)|$($QuietExec.Source)|$($QuietExec.Target)|"
}) + @(
    # UI (M5): default browser state for the final dialog, and Default Apps on the user's request.
    'RouterDetectHttp|51|ROUTER_DEFAULT_HTTP|1|',
    'RouterDetectHttps|51|ROUTER_DEFAULT_HTTPS|1|',
    'RouterDetectUnknown|51|ROUTER_DEFAULT_UNKNOWN|1|',
    "RouterOpenDefaultApps|$(1 + $Continue)|$($QuietExec.Source)|WixShellExec|"
) | Sort-Object
$actionRows = Get-Rows 'SELECT `Action`, `Type`, `Source`, `Target`, `ExtendedType` FROM `CustomAction`' 5
$actualActions = @($actionRows.ToArray() | ForEach-Object { $_ -join '|' }) | Sort-Object
Check "custom actions are exactly the M3, M4 and M5 allowlist ($($expectedActions.Count))" ($null -eq (Compare-Object @($expectedActions) @($actualActions))) "$($actualActions.Count) rows"
$byId = @{}
foreach ($row in $actionRows.ToArray()) { $byId[$row[0]] = $row }
# Each row is an array: add it whole (a pipeline would unroll it into its values).
$execActions = [System.Collections.Generic.List[object[]]]::new()
foreach ($id in $agreed.Keys) { if ($byId.ContainsKey($id)) { $execActions.Add($byId[$id]) } }
Check 'package self-test, legacy-check and init-config are DLL actions of WixQuietExec (native x64)' ($execActions.Count -eq 3 -and @($execActions.ToArray() | Where-Object { ([int]$_[1] -band 0x3F) -ne 1 -or $_[2] -ne $QuietExec.Source -or $_[3] -ne $QuietExec.Target }).Count -eq 0)
Check 'deferred, impersonating the installing user (no elevation)' ($execActions.Count -eq 3 -and @($execActions.ToArray() | Where-Object { ([int]$_[1] -band $Deferred) -eq 0 -or ([int]$_[1] -band $NoImpersonate) -ne 0 }).Count -eq 0)
Check 'return checked and synchronous: nonzero exit fails the installation' ($execActions.Count -eq 3 -and @($execActions.ToArray() | Where-Object { ([int]$_[1] -band ($Continue -bor $Async)) -ne 0 }).Count -eq 0)
Check 'no rollback or commit custom actions' (@($actionRows.ToArray() | Where-Object { ([int]$_[1] -band ($Rollback -bor $Commit)) -ne 0 }).Count -eq 0)
$binaries = @((Get-Rows 'SELECT `Name` FROM `Binary`' 1).ToArray() | ForEach-Object { $_[0] })
$otherBinaries = @($binaries | Where-Object { $_ -ne $QuietExec.Source -and $_ -notlike 'WixUI_Bmp_*' -and $_ -notlike 'WixUI_Ico_*' })
Check 'Binary table: the Util extension custom action DLL and WiX UI images only' (@($binaries | Where-Object { $_ -eq $QuietExec.Source }).Count -eq 1 -and $otherBinaries.Count -eq 0) ($otherBinaries -join ', ')
Check 'every DLL custom action comes from the Util extension' (@($actionRows.ToArray() | Where-Object { ([int]$_[1] -band 0x3F) -eq 1 -and $_[2] -ne $QuietExec.Source }).Count -eq 0)
$conditions = @{}
foreach ($row in (Get-Rows 'SELECT `Action`, `Condition` FROM `InstallExecuteSequence`' 2).ToArray()) { $conditions[$row[0]] = $row[1] }
$ordered = @($sequence.GetEnumerator() | Sort-Object Value | ForEach-Object { $_.Key })
function Get-Next([string]$action) { $i = [array]::IndexOf($ordered, $action); if ($i -lt 0 -or $i + 1 -ge $ordered.Count) { return $null }; return $ordered[$i + 1] }
$ours = @($agreed.Keys | ForEach-Object { "Set$_"; $_ })
Check 'each command line is set right before its action' (@($agreed.Keys | Where-Object { (Get-Next "Set$_") -ne $_ }).Count -eq 0)
Check 'package self-test after InstallFiles, before registration and init-config' (
    $sequence.ContainsKey('RouterPackageSelfTest') -and $sequence['RouterPackageSelfTest'] -gt $sequence['InstallFiles'] -and
    $sequence['RouterPackageSelfTest'] -lt $sequence['WriteRegistryValues'] -and $sequence['RouterPackageSelfTest'] -lt $sequence['RouterInitConfig'] -and
    $sequence['RouterPackageSelfTest'] -gt $sequence['RemoveExistingProducts'])
Check 'legacy-check right after the package self-test, before shortcuts and registry (M4)' (
    (Get-Next 'RouterPackageSelfTest') -eq 'SetRouterLegacyCheck' -and $sequence.ContainsKey('RouterLegacyCheck') -and
    $sequence['RouterLegacyCheck'] -lt $sequence['CreateShortcuts'] -and $sequence['RouterLegacyCheck'] -lt $sequence['WriteRegistryValues'])
Check 'init-config is the last action before InstallFinalize' ((Get-Next 'RouterInitConfig') -eq 'InstallFinalize')
Check "condition $Condition on all $($ours.Count) sequence rows" (@($ours | Where-Object { $conditions[$_] -ne $Condition }).Count -eq 0)
$otherSequences = 0
foreach ($table in 'InstallUISequence', 'AdminUISequence', 'AdminExecuteSequence', 'AdvtExecuteSequence') {
    $otherSequences += @((Get-Rows "SELECT ``Action`` FROM ``$table``" 1).ToArray() | Where-Object { $ours -contains $_[0] }).Count
}
Check 'installer custom actions only in InstallExecuteSequence' ($otherSequences -eq 0) "$otherSequences rows"

# The condition in a real Windows Installer session (OpenPackage, machine state ignored; no action is run).
$scenarios = [ordered]@{
    'clean install' = @{ Expected = 1; Properties = @{} }
    'major upgrade' = @{ Expected = 1; Properties = @{ WIX_UPGRADE_DETECTED = '{00000000-0000-0000-0000-000000000001}' } }
    'repair' = @{ Expected = 1; Properties = @{ REINSTALL = 'ALL'; REINSTALLMODE = 'omus' } }
    'uninstall' = @{ Expected = 0; Properties = @{ REMOVE = 'ALL' } }
    'uninstall (lower case)' = @{ Expected = 0; Properties = @{ REMOVE = 'all' } }
    'old version removed by a major upgrade' = @{ Expected = 0; Properties = @{ REMOVE = 'ALL'; UPGRADINGPRODUCTCODE = '{00000000-0000-0000-0000-000000000002}' } }
}
$session = $null
try {
    $session = $installer.OpenPackage($msi, 1)
    $wrong = @(foreach ($name in $scenarios.Keys) {
        foreach ($p in 'REMOVE', 'REINSTALL', 'REINSTALLMODE', 'WIX_UPGRADE_DETECTED', 'UPGRADINGPRODUCTCODE') {
            [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p, ''))
        }
        foreach ($p in $scenarios[$name].Properties.GetEnumerator()) {
            [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p.Key, $p.Value))
        }
        $result = [int]$session.EvaluateCondition($Condition)
        if ($result -ne $scenarios[$name].Expected) { $name }
    })
    Check "condition runs on clean install, major upgrade, repair; not on uninstall ($($scenarios.Count) scenarios)" ($wrong.Count -eq 0) ($wrong -join ', ')
    $rollbackScenarios = [ordered]@{
        'clean install, rollback disabled' = @{ Expected = 1; Properties = @{ DISABLEROLLBACK = '1' } }
        'upgrade, rollback enabled' = @{ Expected = 1; Properties = @{ WIX_UPGRADE_DETECTED = '{00000000-0000-0000-0000-000000000001}' } }
        'upgrade, DISABLEROLLBACK' = @{ Expected = 0; Properties = @{ WIX_UPGRADE_DETECTED = '{00000000-0000-0000-0000-000000000001}'; DISABLEROLLBACK = '1' } }
        'upgrade, RollbackDisabled (policy)' = @{ Expected = 0; Properties = @{ WIX_UPGRADE_DETECTED = '{00000000-0000-0000-0000-000000000001}'; RollbackDisabled = '1' } }
        'script installation taken over, rollback disabled' = @{ Expected = 0; Properties = @{ ROUTER_PREVIOUS_HANDLER = '"C:\Synthetic\ChromeURLRouter.exe" "%1"'; DISABLEROLLBACK = '1' } }
        'repair or removal, rollback disabled' = @{ Expected = 1; Properties = @{ Installed = '1'; DISABLEROLLBACK = '1'; ROUTER_PREVIOUS_HANDLER = '"C:\Synthetic\ChromeURLRouter.exe" "%1"' } }
    }
    $wrongRollback = @(foreach ($name in $rollbackScenarios.Keys) {
        foreach ($p in 'Installed', 'WIX_UPGRADE_DETECTED', 'DISABLEROLLBACK', 'RollbackDisabled', 'ROUTER_PREVIOUS_HANDLER') {
            [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p, ''))
        }
        foreach ($p in $rollbackScenarios[$name].Properties.GetEnumerator()) {
            [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p.Key, $p.Value))
        }
        if ([int]$session.EvaluateCondition($RollbackCondition) -ne $rollbackScenarios[$name].Expected) { $name }
    })
    Check "rollback launch condition ($($rollbackScenarios.Count) scenarios)" ($wrongRollback.Count -eq 0) ($wrongRollback -join ', ')
}
finally {
    if ($null -ne $session) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($session) }
}

# UI (M5)
$dialogs = @((Get-Rows 'SELECT `Dialog` FROM `Dialog`' 1).ToArray() | ForEach-Object { $_[0] })
$requiredDialogs = 'WelcomeDlg', 'VerifyReadyDlg', 'ProgressDlg', 'MaintenanceWelcomeDlg', 'MaintenanceTypeDlg', 'RouterExitDlg', 'FatalError', 'UserExit', 'CancelDlg', 'ErrorDlg', 'FilesInUse', 'MsiRMFilesInUse'
$forbiddenDialogs = 'LicenseAgreementDlg', 'WelcomeEulaDlg', 'InstallDirDlg', 'BrowseDlg', 'InvalidDirDlg', 'CustomizeDlg', 'FeaturesDlg', 'SetupTypeDlg', 'InstallScopeDlg', 'AdvancedWelcomeEulaDlg', 'ExitDialog'
Check 'standard WiX dialogs present (welcome, ready, progress, maintenance, error, cancel)' (@($requiredDialogs | Where-Object { $dialogs -notcontains $_ }).Count -eq 0) (@($requiredDialogs | Where-Object { $dialogs -notcontains $_ }) -join ', ')
Check 'no license, folder, feature or installation scope page' (@($forbiddenDialogs | Where-Object { $dialogs -contains $_ }).Count -eq 0) (@($forbiddenDialogs | Where-Object { $dialogs -contains $_ }) -join ', ')
$uiSequence = @{}
foreach ($row in (Get-Rows 'SELECT `Action`, `Sequence` FROM `InstallUISequence`' 2).ToArray()) { $uiSequence[$row[0]] = [int]$row[1] }
Check 'RouterExitDlg on success, FatalError on error, UserExit on cancel' ($uiSequence['RouterExitDlg'] -eq -1 -and $uiSequence['FatalError'] -eq -3 -and $uiSequence['UserExit'] -eq -2)
$detect = 'RouterDetectHttp', 'RouterDetectHttps', 'RouterDetectUnknown'
Check 'default browser detection only in InstallUISequence, right after AppSearch' (
    @($detect | Where-Object { -not $uiSequence.ContainsKey($_) -or $uiSequence[$_] -le $uiSequence['AppSearch'] -or $uiSequence[$_] -ge $uiSequence['LaunchConditions'] -or $sequence.ContainsKey($_) }).Count -eq 0)
$scheduledAnywhere = 0
foreach ($table in 'InstallUISequence', 'InstallExecuteSequence', 'AdminUISequence', 'AdminExecuteSequence', 'AdvtExecuteSequence') {
    $scheduledAnywhere += @((Get-Rows "SELECT ``Action`` FROM ``$table``" 1).ToArray() | Where-Object { $_[0] -eq 'RouterOpenDefaultApps' }).Count
}
$openEvents = @((Get-Rows 'SELECT `Dialog_`, `Control_`, `Event`, `Argument`, `Condition` FROM `ControlEvent`' 5).ToArray() | Where-Object { $_[3] -eq 'RouterOpenDefaultApps' })
Check 'Default Apps opens only from the Finish button of RouterExitDlg (never in basic UI or silent mode)' ($scheduledAnywhere -eq 0 -and $openEvents.Count -eq 1 -and $openEvents[0][0] -eq 'RouterExitDlg' -and $openEvents[0][1] -eq 'Finish' -and $openEvents[0][2] -eq 'DoAction' -and $openEvents[0][4] -like '*ROUTER_OPEN_DEFAULTAPPS = "1"')
Check 'Default Apps target is ms-settings:defaultapps' ((Get-Property 'WixShellExecTarget') -eq 'ms-settings:defaultapps')
$locators = @((Get-Rows 'SELECT `Signature_`, `Root`, `Key`, `Name` FROM `RegLocator`' 4).ToArray() | ForEach-Object { "$($_[1])|$($_[2])|$($_[3])" }) | Sort-Object
$expectedLocators = @(foreach ($scheme in 'http', 'https') { foreach ($leaf in 'UserChoice', 'UserChoiceLatest') { "1|Software\Microsoft\Windows\Shell\Associations\UrlAssociations\$scheme\$leaf|ProgId" } }) + @("1|$progIdKey\shell\open\command|") | Sort-Object
Check 'registry only read by AppSearch: HKCU UserChoice and UserChoiceLatest of http and https, and the ProgID command (5 searches)' ($null -eq (Compare-Object @($expectedLocators) @($locators)))
Check 'detection compares with the registered ProgID' (@($actionRows.ToArray() | Where-Object { $_[0] -like 'RouterDetectHttp*' }).Count -eq 2 -and @((Get-Rows 'SELECT `Action`, `Condition` FROM `InstallUISequence`' 2).ToArray() | Where-Object { $_[0] -like 'RouterDetectHttp*' -and $_[1] -like "*`"$progId`"*" }).Count -eq 2)
$perUserProperties = @('ALLUSERS', 'MSIINSTALLPERUSER', 'WixAppFolder', 'WIXUI_INSTALLDIR', 'LicenseAccepted', 'WixUISupportPerUser', 'WixUISupportPerMachine' | Where-Object { $null -ne (Get-Property $_) })
Check 'UI adds no installation scope, folder or license property' ($perUserProperties.Count -eq 0) ($perUserProperties -join ', ')
$controlTexts = @((Get-Rows "SELECT ``Dialog_``, ``Control``, ``Text`` FROM ``Control`` WHERE ``Dialog_`` = 'RouterExitDlg' OR ``Dialog_`` = 'FatalError'" 3).ToArray())
$dashes = @($controlTexts | Where-Object { $_[2] -match '[\u2013\u2014]' })
Check 'no long dashes in the texts of RouterExitDlg and FatalError' ($dashes.Count -eq 0) "$($dashes.Count) controls"
$fatal = @($controlTexts | Where-Object { $_[0] -eq 'FatalError' -and $_[1] -eq 'Description' })
Check 'FatalError is neutral and says how to get the MSI log (legacy-check)' ($fatal.Count -eq 1 -and $fatal[0][2] -like '*/l`*v*' -and $fatal[0][2] -like '*legacy-check*' -and $fatal[0][2] -notmatch 'rolled back|were kept|not been modified|unchanged')

# RouterExitDlg texts in a real Windows Installer session (OpenPackage, machine state ignored; nothing installed).
$showConditions = @{}
foreach ($row in (Get-Rows "SELECT ``Control_``, ``Action``, ``Condition`` FROM ``ControlCondition`` WHERE ``Dialog_`` = 'RouterExitDlg'" 3).ToArray()) { if ($row[1] -eq 'Show') { $showConditions[$row[0]] = $row[2] } }
$openCondition = if ($openEvents.Count -eq 1) { $openEvents[0][4] } else { '0' }
$byDefault = @{ Http = @{ ROUTER_DEFAULT_HTTP = '1' }; Https = @{ ROUTER_DEFAULT_HTTPS = '1' }; Both = @{ ROUTER_DEFAULT_HTTP = '1'; ROUTER_DEFAULT_HTTPS = '1' }; Unknown = @{ ROUTER_DEFAULT_UNKNOWN = '1' }; None = @{} }
$exitScenarios = [ordered]@{
    'clean install' = @{ P = @{ ACTION = 'INSTALL' }; Visible = 'InstallTitle', 'InstallText', 'DefaultApps' }
    'major upgrade' = @{ P = @{ ACTION = 'INSTALL'; WIX_UPGRADE_DETECTED = '{00000000-0000-0000-0000-000000000001}' }; Visible = 'UpgradeTitle', 'UpgradeText' }
    'repair from the maintenance page' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; WixUI_InstallMode = 'Repair' }; Visible = 'RepairTitle', 'RepairText' }
    'repair (msiexec /f)' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; REINSTALL = 'ALL' }; Visible = 'RepairTitle', 'RepairText' }
    'remove, Router default for HTTP and HTTPS' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; WixUI_InstallMode = 'Remove' } + $byDefault.Both; Visible = 'RemoveTitle', 'RemoveText', 'WarnBoth', 'DefaultApps' }
    'remove (msiexec /x), Router default for HTTP only' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; REMOVE = 'ALL' } + $byDefault.Http; Visible = 'RemoveTitle', 'RemoveText', 'WarnHttp', 'DefaultApps' }
    'remove, Router default for HTTPS only' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; WixUI_InstallMode = 'Remove' } + $byDefault.Https; Visible = 'RemoveTitle', 'RemoveText', 'WarnHttps', 'DefaultApps' }
    'remove, default browser not readable' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; REMOVE = 'ALL' } + $byDefault.Unknown; Visible = 'RemoveTitle', 'RemoveText', 'WarnUnknown', 'DefaultApps' }
    'remove, Router not the default' = @{ P = @{ ACTION = 'INSTALL'; Installed = '1'; WixUI_InstallMode = 'Remove' }; Visible = 'RemoveTitle', 'RemoveText' }
    'administrative image' = @{ P = @{ ACTION = 'ADMIN' }; Visible = @('AdminTitle') }
}
$reset = 'ACTION', 'Installed', 'WIX_UPGRADE_DETECTED', 'WixUI_InstallMode', 'REMOVE', 'REINSTALL', 'ROUTER_DEFAULT_HTTP', 'ROUTER_DEFAULT_HTTPS', 'ROUTER_DEFAULT_UNKNOWN', 'ROUTER_OPEN_DEFAULTAPPS', 'ROUTER_HTTP_CHOICE', 'ROUTER_HTTP_LATEST', 'ROUTER_HTTPS_CHOICE', 'ROUTER_HTTPS_LATEST'
$session = $null
try {
    $session = $installer.OpenPackage($msi, 1)
    function Set-SessionProperties([hashtable]$values) {
        foreach ($p in $reset) { [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p, '')) }
        foreach ($p in $values.GetEnumerator()) { [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($p.Key, $p.Value)) }
    }
    $wrongExit = @(foreach ($name in $exitScenarios.Keys) {
        Set-SessionProperties $exitScenarios[$name].P
        $visible = @($showConditions.Keys | Where-Object { [int]$session.EvaluateCondition($showConditions[$_]) -eq 1 } | Sort-Object)
        if ($null -ne (Compare-Object @($exitScenarios[$name].Visible | Sort-Object) $visible)) { "$name ($($visible -join ' '))" }
        # Finish opens Default Apps only when offered and ticked.
        $offered = @($exitScenarios[$name].Visible) -contains 'DefaultApps'
        Set-SessionProperties ($exitScenarios[$name].P + @{ ROUTER_OPEN_DEFAULTAPPS = '1' })
        if (([int]$session.EvaluateCondition($openCondition) -eq 1) -ne $offered) { "$name (Finish action)" }
        Set-SessionProperties $exitScenarios[$name].P
        if ([int]$session.EvaluateCondition($openCondition) -eq 1) { "$name (Finish action without the tick)" }
    })
    Check "final dialog texts and Default Apps offer per mode ($($exitScenarios.Count) scenarios)" ($wrongExit.Count -eq 0) ($wrongExit -join '; ')
    # Detection conditions: a non-Router choice is not reported as Router; a missing value per protocol is unknown.
    $detectConditions = @{}
    foreach ($row in (Get-Rows 'SELECT `Action`, `Condition` FROM `InstallUISequence`' 2).ToArray()) { if ($detect -contains $row[0]) { $detectConditions[$row[0]] = $row[1] } }
    function Get-Detection([hashtable]$values) {
        Set-SessionProperties $values
        foreach ($action in $detect) {
            $property = @{ RouterDetectHttp = 'ROUTER_DEFAULT_HTTP'; RouterDetectHttps = 'ROUTER_DEFAULT_HTTPS'; RouterDetectUnknown = 'ROUTER_DEFAULT_UNKNOWN' }[$action]
            if ([int]$session.EvaluateCondition($detectConditions[$action]) -eq 1) { [void]$session.GetType().InvokeMember('Property', 'SetProperty', $null, $session, @($property, '1')) }
        }
        return (@('ROUTER_DEFAULT_HTTP', 'ROUTER_DEFAULT_HTTPS', 'ROUTER_DEFAULT_UNKNOWN' | ForEach-Object { $prop = [string]$_; if ($session.GetType().InvokeMember('Property', 'GetProperty', $null, $session, @($prop))) { $prop } }) -join ',')
    }
    $detectCases = [ordered]@{
        'Chrome for both' = @{ In = @{ ROUTER_HTTP_CHOICE = 'ChromeHTML'; ROUTER_HTTPS_CHOICE = 'ChromeHTML' }; Out = '' }
        'Router for both' = @{ In = @{ ROUTER_HTTP_CHOICE = $progId; ROUTER_HTTPS_CHOICE = $progId }; Out = 'ROUTER_DEFAULT_HTTP,ROUTER_DEFAULT_HTTPS' }
        'Router for HTTPS in UserChoiceLatest only' = @{ In = @{ ROUTER_HTTP_CHOICE = 'ChromeHTML'; ROUTER_HTTPS_CHOICE = 'ChromeHTML'; ROUTER_HTTPS_LATEST = $progId }; Out = 'ROUTER_DEFAULT_HTTPS' }
        'nothing readable' = @{ In = @{}; Out = 'ROUTER_DEFAULT_UNKNOWN' }
        'HTTPS not readable' = @{ In = @{ ROUTER_HTTP_CHOICE = 'ChromeHTML' }; Out = 'ROUTER_DEFAULT_UNKNOWN' }
    }
    $wrongDetect = @(foreach ($name in $detectCases.Keys) { $got = Get-Detection $detectCases[$name].In; if ($got -ne $detectCases[$name].Out) { "$name ($got)" } })
    Check "default browser detection: Router, other browser, UserChoiceLatest, not readable ($($detectCases.Count) cases)" ($wrongDetect.Count -eq 0) ($wrongDetect -join '; ')
}
finally {
    if ($null -ne $session) { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($session) }
}

$shortcuts = Get-Rows 'SELECT `Shortcut`, `Directory_`, `Name`, `Target`, `Arguments`, `WkDir` FROM `Shortcut`' 6
Check 'exactly one shortcut' ($shortcuts.Count -eq 1) "$($shortcuts.Count) found"
if ($shortcuts.Count -eq 1) {
    $link = $shortcuts[0]
    Check "Start menu shortcut '$shortcutName'" ($link[1] -eq 'ProgramMenuFolder' -and ((Get-LongName $link[2]) + '.lnk') -eq $shortcutName)
    Check 'shortcut starts the installed EXE with --settings (not advertised)' ($link[3] -eq $exe -and $link[4] -eq '--settings')
}
$legacyRemove = @((Get-Rows 'SELECT `FileKey`, `Component_`, `FileName`, `DirProperty`, `InstallMode` FROM `RemoveFile`' 5).ToArray() | Where-Object { (Get-LongName $_[2]) -eq $legacyShortcutName -and $_[3] -eq 'ProgramMenuFolder' -and $_[4] -eq '1' })
Check "legacy Start menu shortcut '$legacyShortcutName' removed on install (no duplicate entry)" ($legacyRemove.Count -eq 1)
Check 'no AppUserModelID or other shortcut properties' ((Get-Rows 'SELECT `MsiShortcutProperty` FROM `MsiShortcutProperty`' 1).Count -eq 0)

[void][Runtime.InteropServices.Marshal]::ReleaseComObject($summary)
[void][Runtime.InteropServices.Marshal]::ReleaseComObject($database)
[void][Runtime.InteropServices.Marshal]::ReleaseComObject($installer)

# Public release readiness
$needles = [System.Collections.Generic.List[string]]::new()
$scanScopes = @()
if ($NoHostIdentityCheck) {
    Write-Host '  SKIP  user name and profile path scan (-NoHostIdentityCheck)'
}
else {
    if ($env:USERNAME.Length -ge 3) { $needles.Add($env:USERNAME) }
    $needles.Add($env:USERPROFILE)
    $scanScopes += 'user name and profile path'
}
if ($NoUserConfigCheck) {
    Write-Host '  SKIP  local rule domain scan (-NoUserConfigCheck)'
}
else {
    $domainCount = 0
    $config = Join-Path $env:LOCALAPPDATA 'ChromeURLRouter\config.json'
    if (Test-Path -LiteralPath $config) {
        $json = Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
        foreach ($rule in @($json.rules)) { if ($rule.domain -and $rule.domain.Length -ge 4) { $needles.Add([string]$rule.domain); $domainCount++ } }
    }
    $scanScopes += "local rule domains ($domainCount domains checked)"
}
if ($DenylistPath) {
    $entries = @(Get-Content -LiteralPath $DenylistPath -Encoding utf8 | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
    if ($entries.Count -eq 0) { throw 'The denylist file has no entries.' }
    foreach ($entry in $entries) { $needles.Add($entry) }
    $scanScopes += "local denylist ($($entries.Count) entries)"
}
if ($needles.Count -eq 0) {
    Write-Host '  SKIP  payload privacy scan (no search patterns)'
}
else {
    $latin1 = [Text.Encoding]::Latin1
    $patterns = @($needles | ForEach-Object { $_; $latin1.GetString([Text.Encoding]::Unicode.GetBytes($_)) })
    $hits = 0
    foreach ($path in @(Get-ChildItem -LiteralPath $stage -Recurse -File | ForEach-Object { $_.FullName }) + $msi) {
        $text = $latin1.GetString([IO.File]::ReadAllBytes($path))
        foreach ($pattern in $patterns) { if ($text.IndexOf($pattern, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hits++; break } }
    }
    Check "no $($scanScopes -join ' or ') in the payload and MSI" ($hits -eq 0) "$hits files"
}

Write-Host "Result: $script:passed passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
