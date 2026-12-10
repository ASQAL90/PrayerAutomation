#Requires -Version 5.1
<#
.SYNOPSIS
    Probe read-only for the lock-screen image stream on Windows.

.DESCRIPTION
    Calls Windows.System.UserProfile.LockScreen.GetImageStream() and records
    whether the object is returned and whether its bytes can actually be read.
    It reports the current mode flags, the original Picture path when available,
    and the configured Slideshow folders. This script never changes the
    lock-screen image, mode, or history. Run it with Windows PowerShell 5.1,
    not PowerShell 7.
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

function Read-NetStream {
    param($RandomAccessStream)
    $netStream = $null
    $memory = $null
    try {
        $netStream = [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($RandomAccessStream)
        $memory = New-Object System.IO.MemoryStream
        $netStream.CopyTo($memory)
        return ,$memory.ToArray()
    }
    finally {
        if ($null -ne $memory) { $memory.Dispose() }
        if ($null -ne $netStream) { $netStream.Dispose() }
    }
}

function Read-DataReader {
    param($RandomAccessStream, [uint64]$Size)
    $input = $null
    $reader = $null
    $output = $null
    try {
        $input = $RandomAccessStream.GetInputStreamAt(0)
        $reader = [Windows.Storage.Streams.DataReader]::new($input)
        $output = New-Object System.IO.MemoryStream
        $chunkSize = [uint32]262144
        $maxBytes = [uint64]268435456
        if ($Size -gt 0) {
            $remaining = $Size
            while ($remaining -gt 0) {
                $request = [uint32][Math]::Min([uint64]$chunkSize, $remaining)
                $loaded = Await ($reader.LoadAsync($request)) ([uint32])
                if ($loaded -eq 0) { break }
                $chunk = New-Object byte[] $loaded
                $reader.ReadBytes($chunk)
                $output.Write($chunk, 0, $chunk.Length)
                $remaining -= $loaded
                if ($output.Length -gt $maxBytes) { throw 'Ukuran stream melebihi batas 256 MB.' }
            }
        }
        else {
            while ($true) {
                $loaded = Await ($reader.LoadAsync($chunkSize)) ([uint32])
                if ($loaded -eq 0) { break }
                $chunk = New-Object byte[] $loaded
                $reader.ReadBytes($chunk)
                $output.Write($chunk, 0, $chunk.Length)
                if ($output.Length -gt $maxBytes) { throw 'Ukuran stream melebihi batas 256 MB.' }
            }
        }
        if ($output.Length -eq 0) { throw 'DataReader tidak mengembalikan byte.' }
        return ,$output.ToArray()
    }
    finally {
        if ($null -ne $output) { $output.Dispose() }
        if ($null -ne $reader) { $reader.Dispose() }
        if ($null -ne $input) { $input.Dispose() }
    }
}

function Write-SlideshowDirectories {
    $extensions = @('.jpg', '.jpeg', '.png', '.bmp', '.gif', '.webp')
    for ($index = 1; $index -le 4; $index++) {
        $name = 'SlideshowDirectoryPath' + $index
        try {
            $folder = [string](Get-ItemPropertyValue -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lock Screen' -Name $name -ErrorAction Stop)
        }
        catch {
            Write-Report ('slideshow.' + $name + '=tidak ada')
            continue
        }
        if ([string]::IsNullOrWhiteSpace($folder)) {
            Write-Report ('slideshow.' + $name + '=kosong')
            continue
        }
        Write-Report ('slideshow.' + $name + '=' + $folder)
        $exists = Test-Path -LiteralPath $folder -PathType Container
        Write-Report ('slideshow.' + $name + '.exists=' + $(if ($exists) { 'true' } else { 'false' }))
        if (-not $exists) { continue }
        try {
            $files = @(Get-ChildItem -LiteralPath $folder -File -ErrorAction Stop |
                Where-Object { $extensions -contains $_.Extension.ToLowerInvariant() })
            Write-Report ('slideshow.' + $name + '.images=' + $files.Count)
            if ($files.Count -gt 0) {
                Write-Report ('slideshow.' + $name + '.first=' + $files[0].Name)
            }
        }
        catch {
            Write-Report ('slideshow.' + $name + '.error=' + (Format-Error $_))
            Write-Report ('slideshow.' + $name + '.pesan=' + $_.Exception.Message)
        }
    }
}

try {
    Write-Report "Ayo Jama'ah - probe gambar lock screen v3 (hanya baca)"
    Write-Report ('Waktu: ' + (Get-Date).ToString('o'))
    Write-Report ('Windows: ' + [System.Environment]::OSVersion.VersionString)
    Write-Report ('PowerShell: ' + $PSVersionTable.PSVersion.ToString())
    Write-Report ('Proses: ' + [System.Diagnostics.Process]::GetCurrentProcess().ProcessName)
    Write-Report 'probe_version=3'
    Write-Report ''

    $slideshow = Read-ModeFlag 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lock Screen' 'SlideshowEnabled'
    $spotlight = Read-ModeFlag 'HKCU:\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager' 'RotatingLockScreenEnabled'
    Write-Report ('mode.SlideshowEnabled=' + $slideshow)
    Write-Report ('mode.RotatingLockScreenEnabled=' + $spotlight)
    $modeGuess = if ($slideshow -eq '1') { 'Slideshow' } elseif ($spotlight -eq '1') { 'Spotlight' } else { 'Picture' }
    Write-Report ('mode_tebakan=' + $modeGuess)
    Write-Report ''
    Write-SlideshowDirectories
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
        $null = [Windows.Storage.Streams.IRandomAccessStream, Windows.Storage.Streams, ContentType=WindowsRuntime]
        $null = [Windows.Storage.Streams.DataReader, Windows.Storage.Streams, ContentType=WindowsRuntime]
        Write-Report 'winrt_streams=ok'
    }
    catch {
        Write-Report ('winrt_streams=error:' + (Format-Error $_))
        Write-Report ('pesan=' + $_.Exception.Message)
    }

    $originalSha = $null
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
                $originalSha = (Get-FileHash -LiteralPath $originalPath -Algorithm SHA256).Hash
                Write-Report ('original_image_sha256=' + $originalSha)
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

    $asTaskGeneric = $null
    try {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() |
            Where-Object {
                $_.Name -eq 'AsTask' -and
                $_.GetParameters().Count -eq 1 -and
                $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
            })[0]
        if ($null -eq $asTaskGeneric) { throw 'Metode AsTask generik tidak ditemukan.' }
        Write-Report 'winrt_await=ok'
    }
    catch {
        Write-Report ('winrt_await=error:' + (Format-Error $_))
        Write-Report ('winrt_await.pesan=' + $_.Exception.Message)
    }
    function Await {
        param($WinRtTask, $ResultType)
        $asTask = $asTaskGeneric.MakeGenericMethod($ResultType)
        $netTask = $asTask.Invoke($null, @($WinRtTask))
        $netTask.Wait(-1) | Out-Null
        return $netTask.Result
    }

    $stream = $null
    $bytes = $null
    $size = $null
    try {
        $stream = [Windows.System.UserProfile.LockScreen]::GetImageStream()
        if ($null -eq $stream) {
            Write-Report 'get_image_stream_object=null'
            Write-Report 'stream_read=error:objek stream null'
        }
        else {
            Write-Report 'get_image_stream_object=ok'
            Write-Report ('stream_type=' + $stream.GetType().FullName)
            try {
                $size = [uint64]$stream.Size
                Write-Report ('stream_size=' + $size)
            }
            catch {
                Write-Report ('stream_size=error:' + (Format-Error $_))
                Write-Report ('stream_size.pesan=' + $_.Exception.Message)
            }
            try {
                Write-Report ('stream_can_read=' + [string]$stream.CanRead)
            }
            catch {
                Write-Report ('stream_can_read=error:' + $_.Exception.Message)
            }
            try {
                Write-Report ('stream_position=' + [uint64]$stream.Position)
            }
            catch {
                Write-Report ('stream_position=error:' + $_.Exception.Message)
            }

            try {
                Write-Report 'stream_read_strategy=random_access_stream'
                $null = $stream.Seek(0)
                $randomAccess = $stream -as [Windows.Storage.Streams.IRandomAccessStream]
                if ($null -eq $randomAccess) { throw 'Objek stream tidak dapat di-cast ke IRandomAccessStream.' }
                $bytes = Read-NetStream $randomAccess
                Write-Report 'stream_read.random_access_stream=ok'
            }
            catch {
                Write-Report ('stream_read.random_access_stream=error:' + (Format-Error $_))
                Write-Report ('stream_read.random_access_stream.pesan=' + $_.Exception.Message)
            }

            if ($null -eq $bytes) {
                try {
                    Write-Report 'stream_read_strategy=net_stream_direct'
                    $null = $stream.Seek(0)
                    $bytes = Read-NetStream $stream
                    Write-Report 'stream_read.net_stream_direct=ok'
                }
                catch {
                    Write-Report ('stream_read.net_stream_direct=error:' + (Format-Error $_))
                    Write-Report ('stream_read.net_stream_direct.pesan=' + $_.Exception.Message)
                }
            }

            if ($null -eq $bytes) {
                try {
                    Write-Report 'stream_read_strategy=input_stream'
                    $null = $stream.Seek(0)
                    $inputStream = $stream -as [Windows.Storage.Streams.IInputStream]
                    if ($null -eq $inputStream) { throw 'Objek stream tidak dapat di-cast ke IInputStream.' }
                    $bytes = Read-NetStream $inputStream
                    Write-Report 'stream_read.input_stream=ok'
                }
                catch {
                    Write-Report ('stream_read.input_stream=error:' + (Format-Error $_))
                    Write-Report ('stream_read.input_stream.pesan=' + $_.Exception.Message)
                }
            }

            if ($null -eq $bytes) {
                try {
                    if ($null -eq $asTaskGeneric) { throw 'Await WinRT tidak tersedia; DataReader tidak bisa dipakai.' }
                    Write-Report 'stream_read_strategy=data_reader'
                    $null = $stream.Seek(0)
                    $readerSize = if ($null -eq $size) { [uint64]0 } else { [uint64]$size }
                    $bytes = Read-DataReader $stream $readerSize
                    Write-Report 'stream_read.data_reader=ok'
                }
                catch {
                    Write-Report ('stream_read.data_reader=error:' + (Format-Error $_))
                    Write-Report ('stream_read.data_reader.pesan=' + $_.Exception.Message)
                }
            }

            if ($null -eq $bytes -or $bytes.Length -eq 0) {
                Write-Report 'stream_read=error:tidak ada byte'
            }
            else {
                Write-Report 'stream_read=ok'
                Write-Report ('stream_bytes=' + $bytes.Length)
                $sha = [System.Security.Cryptography.SHA256]::Create()
                try {
                    $hashBytes = $sha.ComputeHash($bytes)
                }
                finally {
                    $sha.Dispose()
                }
                $streamSha = ([System.BitConverter]::ToString($hashBytes) -replace '-', '')
                Write-Report ('stream_sha256=' + $streamSha)
                if ($null -eq $originalSha) {
                    Write-Report 'stream_matches_original_image=tidak diketahui'
                }
                elseif ([string]::Equals($streamSha, $originalSha, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Write-Report 'stream_matches_original_image=ya'
                }
                else {
                    Write-Report 'stream_matches_original_image=tidak'
                }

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
        Write-Report ('get_image_stream_object=error:' + (Format-Error $_))
        Write-Report ('pesan=' + $_.Exception.Message)
        Write-Report 'stream_read=error:tidak ada objek stream'
    }
    finally {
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
