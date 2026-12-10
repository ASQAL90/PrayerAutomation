#Requires -Version 5.1
<#
.SYNOPSIS
    Probe read-only for the lock-screen image stream on Windows.

.DESCRIPTION
    Calls Windows.System.UserProfile.LockScreen.GetImageStream() and records
    whether the call succeeds, the bytes/hash/dimensions when it does, and the
    current mode flags. This script never changes the lock-screen image, mode,
    or history. Run it with Windows PowerShell 5.1, not PowerShell 7.
#>
[CmdletBinding()]
param(
    [string]$OutputDirectory = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$probeDirectory = Join-Path $OutputDirectory ('lockscreen-probe-' + $stamp)
New-Item -ItemType Directory -Path $probeDirectory -Force | Out-Null
$reportPath = Join-Path $probeDirectory 'hasil.txt'
$lines = New-Object 'System.Collections.Generic.List[string]'

function Write-Report {
    param([string]$Text)
    $lines.Add($Text)
    Write-Host $Text
}

function Format-HResult {
    param([long]$HResult)
    return ('0x{0:X8}' -f ($HResult -band 0xFFFFFFFFL))
}

function Format-Error {
    param($ErrorRecord)
    $exception = $ErrorRecord.Exception
    $text = $exception.GetType().FullName + ':' + (Format-HResult $exception.HResult)
    if ($null -ne $exception.InnerException) {
        $inner = $exception.InnerException
        $text += ' inner=' + $inner.GetType().FullName + ':' + (Format-HResult $inner.HResult) +
            ' inner_pesan=' + $inner.Message
    }
    return $text
}

function Read-ModeFlag {
    param([string]$Path, [string]$Name)
    try {
        return [string](Get-ItemPropertyValue -Path $Path -Name $Name -ErrorAction Stop)
    }
    catch {
        return 'tidak ada'
    }
}

try {
    Write-Report "Ayo Jama'ah - probe gambar lock screen (hanya baca)"
    Write-Report ('Waktu: ' + (Get-Date).ToString('o'))
    Write-Report ('Windows: ' + [System.Environment]::OSVersion.VersionString)
    Write-Report ('PowerShell: ' + $PSVersionTable.PSVersion.ToString())
    Write-Report ('Proses: ' + [System.Diagnostics.Process]::GetCurrentProcess().ProcessName)
    Write-Report ''

    Write-Report ('mode.SlideshowEnabled=' + (Read-ModeFlag 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lock Screen' 'SlideshowEnabled'))
    Write-Report ('mode.RotatingLockScreenEnabled=' + (Read-ModeFlag 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager' 'RotatingLockScreenEnabled'))
    Write-Report ''

    try {
        $null = [Windows.System.UserProfile.LockScreen, Windows.System.UserProfile, ContentType=WindowsRuntime]
        Write-Report 'winrt=ok'
    }
    catch {
        Write-Report ('winrt=error:' + (Format-Error $_))
        Write-Report ('pesan=' + $_.Exception.Message)
        return
    }

    try {
        $original = [Windows.System.UserProfile.LockScreen]::OriginalImageFile
        if ($null -eq $original) {
            Write-Report 'original_image=null'
        }
        else {
            $originalPath = [string]$original.Path
            Write-Report ('original_image_path=' + $originalPath)
            if (-not [string]::IsNullOrWhiteSpace($originalPath) -and (Test-Path -LiteralPath $originalPath -PathType Leaf)) {
                Write-Report ('original_image_bytes=' + (Get-Item -LiteralPath $originalPath).Length)
                Write-Report ('original_image_sha256=' + (Get-FileHash -LiteralPath $originalPath -Algorithm SHA256).Hash)
            }
            else {
                Write-Report 'original_image_file=tidak terbaca'
            }
        }
    }
    catch {
        Write-Report ('original_image=error:' + (Format-Error $_))
        Write-Report ('pesan=' + $_.Exception.Message)
    }

    $stream = $null
    $netStream = $null
    $memory = $null
    try {
        $stream = [Windows.System.UserProfile.LockScreen]::GetImageStream()
        if ($null -eq $stream) {
            Write-Report 'get_image_stream=null'
        }
        else {
            Write-Report 'get_image_stream=ok'
            Add-Type -AssemblyName System.Runtime.WindowsRuntime
            $netStream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($stream)
            $memory = New-Object System.IO.MemoryStream
            $netStream.CopyTo($memory)
            $bytes = $memory.ToArray()
            Write-Report ('stream_bytes=' + $bytes.Length)
            if ($bytes.Length -gt 0) {
                $sha = [System.Security.Cryptography.SHA256]::Create()
                try {
                    $hashBytes = $sha.ComputeHash($bytes)
                }
                finally {
                    $sha.Dispose()
                }
                Write-Report ('stream_sha256=' + ([System.BitConverter]::ToString($hashBytes) -replace '-', ''))

                $extension = '.bin'
                if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xFF -and $bytes[1] -eq 0xD8 -and $bytes[2] -eq 0xFF) {
                    $extension = '.jpg'
                }
                elseif ($bytes.Length -ge 8 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50 -and $bytes[2] -eq 0x4E -and $bytes[3] -eq 0x47) {
                    $extension = '.png'
                }

                $imagePath = Join-Path $probeDirectory ('gambar-lock-screen' + $extension)
                [System.IO.File]::WriteAllBytes($imagePath, $bytes)
                Write-Report ('stream_saved=' + $imagePath)

                if ($extension -ne '.bin') {
                    try {
                        Add-Type -AssemblyName System.Drawing
                        $image = [System.Drawing.Image]::FromFile($imagePath)
                        try {
                            Write-Report ('stream_dimensions=' + $image.Width + 'x' + $image.Height)
                        }
                        finally {
                            $image.Dispose()
                        }
                    }
                    catch {
                        Write-Report ('stream_decode=error:' + $_.Exception.Message)
                    }
                }
            }
        }
    }
    catch {
        Write-Report ('get_image_stream=error:' + (Format-Error $_))
        Write-Report ('pesan=' + $_.Exception.Message)
    }
    finally {
        if ($null -ne $memory) { $memory.Dispose() }
        if ($null -ne $netStream) { $netStream.Dispose() }
        if ($null -ne $stream) {
            try { $stream.Dispose() }
            catch { try { $stream.Close() } catch { } }
        }
    }

    Write-Report ''
    Write-Report 'Catatan: probe ini hanya membaca. Gambar, mode, dan riwayat lock screen tidak diubah.'
}
finally {
    $lines | Set-Content -LiteralPath $reportPath -Encoding UTF8
    Write-Host ''
    Write-Host ('Laporan disimpan: ' + $reportPath)
}
