# Prepares Endpoint boards for shipping, one after another, on a PC with
# endpoint-cli: writes the project key into each board for good, installs the
# application package, protects the application, and logs every board in a
# CSV file.
#
#   .\factory.ps1 -Key project.key -Package MyProduct-1.2.0.epu
#   .\factory.ps1 -Key project.key -Package MyProduct-1.2.0.epu -LockBoot emmc
#
# Plug in one board, wait for "done", unplug it, plug in the next.
#
# -Key       the project key (endpoint-cli key create). Boards keep it for
#            good; keep the file safe and private.
# -Package   the application package, made with the same key
#            (endpoint-cli pack app --key project.key ...). By default the
#            package also makes the board start the app at every boot, and
#            "pack app --encrypt" packs files encrypted.
# -Firmware  optional: a firmware package from GHI Electronics, installed first
#            when the board runs an older firmware.
# -LockBoot  optional: emmc, or emmc,sd. Disables for good every other way to
#            start the board (USB, UART, ...). emmc gives the
#            strongest protection and needs boards started from their eMMC;
#            emmc,sd also keeps the SD card.
# -Log       the CSV log (default factory-log.csv): board serial number,
#            firmware, application, key fingerprint, boot sources and result.
# -NoProtect install without protecting the application (for a trial run).
#
# Writing the key, protecting the application and locking the boot sources
# cannot be undone. The protection can be removed 3 times in a board's life,
# only with the project key (endpoint-cli unprotect), which erases its
# applications and data. Removing it does not bring the boot sources back.

param(
    [Parameter(Mandatory = $true)] [string] $Key,
    [Parameter(Mandatory = $true)] [string] $Package,
    [string] $Firmware,
    [string[]] $LockBoot,
    [string] $Log = "factory-log.csv",
    [switch] $NoProtect,
    [string] $Cli = "endpoint-cli.exe"
)

$ErrorActionPreference = "Stop"

# -LockBoot emmc,sd arrives as two values unless quoted
$bootKeep = ($LockBoot -join ",").ToLower()
if ($bootKeep -and $bootKeep -notin @("emmc", "emmc,sd")) {
    throw "-LockBoot must be emmc or emmc,sd"
}

function Invoke-Cli {
    $output = & $Cli @args 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw ($output.Trim() -replace '^endpoint-cli: ', '')
    }
    return $output.Trim()
}

# The connected board's information, or $null while none is connected
function Get-Board {
    $json = & $Cli info --json 2>$null | Out-String
    if ($LASTEXITCODE -ne 0) {
        return $null
    }
    return $json | ConvertFrom-Json
}

function Wait-Board([string] $serial) {
    while ($true) {
        $board = Get-Board
        if ($board -and (-not $serial -or $board.serial -eq $serial)) {
            return $board
        }
        Start-Sleep -Seconds 2
    }
}

function Wait-Gone([string] $serial) {
    while ($true) {
        $board = Get-Board
        if (-not $board -or $board.serial -ne $serial) {
            return
        }
        Start-Sleep -Seconds 2
    }
}

# Installs a package; the board restarts. endpoint-cli waits until the board
# keeps the new version (about 30 s) and fails if it went back to the old one.
function Install-Package([string] $serial, [string] $path) {
    Invoke-Cli --board $serial update $path | Out-Null
    Wait-Board $serial | Out-Null
}

# The key's fingerprint, as the boards show it: the first 8 bytes of its SHA-256
$hex = (Get-Content $Key -Raw).Trim()
$keyBytes = [byte[]]::new($hex.Length / 2)
for ($i = 0; $i -lt $keyBytes.Length; $i++) {
    $keyBytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16)
}
$sha = [System.Security.Cryptography.SHA256]::Create()
$fingerprint = ([BitConverter]::ToString($sha.ComputeHash($keyBytes), 0, 8) -replace '-', '').ToLower()

# True if "endpoint-cli key info" says the application is protected (its last line)
function Test-Protected {
    $lines = (Invoke-Cli key info) -split "`r?`n"
    return $lines[-1].Trim() -eq "protected"
}

# The boot sources "endpoint-cli key info" shows: "all", "emmc only" or "emmc and sd only"
function Get-BootSources {
    foreach ($line in ((Invoke-Cli key info) -split "`r?`n")) {
        if ($line -match '^boot sources: (.+)$') {
            return $Matches[1].Trim()
        }
    }
    return ""
}

if (-not (Test-Path $Log)) {
    "date,serial,firmware,application,key,boot,protected,result" | Out-File $Log -Encoding utf8
}

Write-Host "Project key $fingerprint. Plug in a board (Ctrl+C to stop)."
while ($true) {
    $board = Wait-Board $null
    $serial = $board.serial
    $result = "done"
    $protected = $false
    Write-Host ""
    Write-Host "Board $serial, firmware $($board.firmwareVersion)"
    try {
        # Firmware first, when the board's is older
        if ($Firmware) {
            Write-Host "  firmware..."
            try {
                Install-Package $serial $Firmware
            }
            catch {
                if ($_.Exception.Message -notmatch "older|already running") {
                    throw
                }
            }
        }

        # The project key, once per board (a board holds one key, for good)
        $keys = Invoke-Cli key info $Key
        if ($keys -notmatch "key: $fingerprint") {
            if ($keys -notmatch "key: none") {
                throw "the board holds another project key"
            }
            Write-Host "  writing the project key..."
            Invoke-Cli key write $Key --yes | Out-Null
        }

        # The application; a board done before (a run that stopped at a later
        # step) already has this version, which is fine
        Write-Host "  application..."
        try {
            Install-Package $serial $Package
        }
        catch {
            if ($_.Exception.Message -notmatch ' (\S+) is not newer than the installed (\S+)$' -or $Matches[1] -ne $Matches[2]) {
                throw
            }
            Write-Host "  (already installed)"
        }

        # Boot sources ("emmc only" is the strictest setting, so it also
        # satisfies emmc,sd)
        $protected = Test-Protected
        if ($bootKeep) {
            $want = if ($bootKeep -eq "emmc") { "emmc only" } else { "emmc and sd only" }
            $boot = Get-BootSources
            if ($boot -ne $want -and $boot -ne "emmc only") {
                Write-Host "  locking the boot sources..."
                Invoke-Cli lock-boot --allow $bootKeep --yes | Out-Null
            }
        }

        if (-not $NoProtect -and -not $protected) {
            Write-Host "  protecting the application..."
            Invoke-Cli protect --yes | Out-Null
            $protected = $true
        }
        $after = Get-Board
        Write-Host "Board $serial done. Unplug it."
    }
    catch {
        $result = "failed: $($_.Exception.Message)"
        $after = Get-Board
        Write-Host "Board $serial FAILED: $($_.Exception.Message)" -ForegroundColor Red
    }

    $boot = try { Get-BootSources } catch { "" }
    $line = '{0},{1},{2},"{3}",{4},"{5}",{6},"{7}"' -f (Get-Date -Format "yyyy-MM-dd HH:mm:ss"), $serial,
        $after.firmwareVersion, (Split-Path $Package -Leaf), $fingerprint, $boot, [bool]$protected, $result
    $line | Out-File $Log -Append -Encoding utf8
    Wait-Gone $serial
    Write-Host "Plug in the next board."
}
