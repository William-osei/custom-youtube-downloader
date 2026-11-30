[CmdletBinding()]
param([Parameter(Mandatory=$true)] [string]$Application)

$ErrorActionPreference = 'Stop'
# The Windows assembly targets .NET Framework and uses its JavaScriptSerializer.
if ($PSVersionTable.PSEdition -eq 'Core') {
    & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File $PSCommandPath -Application $Application
    if ($LASTEXITCODE) { throw 'Source audio regression checks failed.' }
    return
}

$tools = Join-Path (Split-Path $PSScriptRoot) 'tools'
$assembler = [Reflection.Assembly]::LoadFrom((Resolve-Path $Application).Path)
$worker = $assembler.GetType('CustomYouTubeDownloader.DownloadWorker', $true)
$flags = [Reflection.BindingFlags]'NonPublic,Static'
$arguments = $worker.GetMethod('CreateArguments', $flags)
$verifyAudio = $worker.GetMethod('CheckSourceAudio', $flags)
$root = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('cyd-source-audio-' + [Guid]::NewGuid().ToString('N')))).FullName
$id = 'audioTest01'

function Stream-Format($id, $file, $codec, $language, $rank) {
    $item = @{format_id=$id; url=([Uri](Join-Path $root $file)).AbsoluteUri; ext=([IO.Path]::GetExtension($file).TrimStart('.')); protocol='file';
        vcodec='none'; acodec=$codec; language=$language; language_preference=$rank }
    return $item
}

function Test-Case($name, $formats, $mp4, $expectedLanguages, $expectedNote, $onlyLanguage = $null) {
    $out = [IO.Directory]::CreateDirectory((Join-Path $root $name)).FullName
    $metadata = @{id=$id; title='Episode'; extractor='generic'; extractor_key='Generic'; formats=@($formats); webpage_url='https://example.invalid/source'}
    [IO.File]::WriteAllText((Join-Path $out 'fixture.json'), (ConvertTo-Json $metadata -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $url = 'https://www.youtube.com/watch?v=' + $id
    $opts = $arguments.Invoke($null, @([string]$url,[string]$out,[string]$tools,'node',0,[bool]$mp4,60,'',$true,$false,$onlyLanguage))
    # Use the production selector, merge rules, output template and emitted track metadata on local streams.
    $options = @($opts.GetRange(0,$opts.Count-2)) + @('--enable-file-urls','--load-info-json',(Join-Path $out 'fixture.json'))
    $lines = @(& (Join-Path $tools 'yt-dlp.exe') @options)
    if ($LASTEXITCODE) { throw "$name could not download local fixture." }
    $record = @($lines | Where-Object {$_ -like 'CYD_TRACKS:*'})[-1] -replace '^CYD_TRACKS:', ''
    $media = @($lines | Where-Object {$_ -like 'CYD_FILE:*'})[-1] -replace '^CYD_FILE:', ''
    if (!$record -or !$media -or [IO.Path]::GetFileName($media) -notmatch '\[YT ') { throw "$name did not report a separate source-track file." }
    $verifyArgs = @([string]$tools,[string]$media,[bool]$mp4,[string]$record,[Threading.CancellationToken]::None)
    $note = $verifyAudio.Invoke($null, $verifyArgs)
    if ($note -ne $expectedNote) { throw "$name unexpected audio result: $note" }
    $raw = & (Join-Path $tools 'ffprobe.exe') -v error -select_streams a -show_entries 'stream=codec_name:stream_tags=language,title,handler_name:stream_disposition=default' -of json $media
    if ($LASTEXITCODE) { throw "$name probe failed." }
    $tracks = @(($raw -join [Environment]::NewLine | ConvertFrom-Json).streams)
    $langs = @($tracks | ForEach-Object {$_.tags.language})
    if (($langs -join ',') -ne ($expectedLanguages -join ',')) { throw "$name expected $expectedLanguages, got $langs." }
    if ($mp4 -and @($tracks | Where-Object codec_name -ne 'aac').Count) { throw "$name contains incompatible MP4 audio." }
    if ($tracks.Count -eq 2 -and $tracks[0].disposition.default -ne 1) { throw "$name did not retain English as the default track." }
    $before = [IO.File]::GetLastWriteTimeUtc($media)
    $again = $verifyAudio.Invoke($null, $verifyArgs)
    if ($again -ne $note -or [IO.File]::GetLastWriteTimeUtc($media) -ne $before) { throw "$name changed the file on repeat verification." }
}

try {
    $ffmpeg = Join-Path $tools 'ffmpeg.exe'
    & $ffmpeg -nostdin -v error -f lavfi -i 'color=s=160x90:r=10:d=1' -c:v libx264 -an (Join-Path $root 'video.mp4')
    if ($LASTEXITCODE) { throw 'Could not generate test video.' }
    & $ffmpeg -nostdin -v error -f lavfi -i 'sine=frequency=350:duration=1' -c:a aac (Join-Path $root 'original.m4a')
    if ($LASTEXITCODE) { throw 'Could not generate test AAC.' }
    & $ffmpeg -nostdin -v error -f lavfi -i 'sine=frequency=700:duration=1' -c:a libopus (Join-Path $root 'english.webm')
    if ($LASTEXITCODE) { throw 'Could not generate test Opus.' }
    & $ffmpeg -nostdin -v error -i (Join-Path $root 'video.mp4') -i (Join-Path $root 'original.m4a') -c copy (Join-Path $root 'combined.mp4')
    if ($LASTEXITCODE) { throw 'Could not generate a combined video.' }
    $video = Stream-Format 'v' 'video.mp4' 'none' $null -1
    $video.vcodec = 'avc1.42c00b'
    $video.height = 90
    $original = Stream-Format 'vi' 'original.m4a' 'mp4a.40.2' 'vi' 10
    $english = Stream-Format 'en' 'english.webm' 'opus' 'en-US' 5
    $described = Stream-Format 'descriptive' 'original.m4a' 'mp4a.40.2' 'en-desc' -10
    $described.format_note = 'English descriptive'
    $both = 'YouTube English audio and another source audio track saved.'
    Test-Case 'mkv' @($video,$original,$english,$described) $false @('eng','vie') $both
    Test-Case 'mp4' @($video,$original,$english,$described) $true @('eng','vie') $both
    Test-Case 'English only' @($video,$original,$english,$described) $true @('eng') 'YouTube English audio saved.' 'English'
    $chinese = Stream-Format 'zh' 'original.m4a' 'mp4a.40.2' 'cmn-Hans' 5
    Test-Case 'Chinese only' @($video,$original,$english,$chinese) $false @('cmn') 'No audio track labeled English was found in the saved video.' 'Chinese'
    Test-Case 'original only' @($video,$original) $true @('vie') 'No audio track labeled English was found in the saved video.'
    $english.language_preference = 10
    $original.language_preference = 5
    Test-Case 'English original' @($video,$original,$english) $false @('eng') 'YouTube English audio saved.'
    $combined = Stream-Format 'progressive' 'combined.mp4' 'mp4a.40.2' 'en' 10
    $combined.vcodec = 'avc1.42c00b'
    $combined.height = 90
    Test-Case 'combined English' @($combined) $true @('eng') 'YouTube English audio saved.'
    Write-Output 'Real downloader format selection, native audio, default track, AAC conversion, fallback and repeat checks passed.'
}
finally {
    $dir = Get-Item -LiteralPath $root
    if ($dir.Name -match '^cyd-source-audio-[0-9a-f]{32}$' -and $dir.Parent.FullName -eq [IO.Path]::GetTempPath().TrimEnd('\')) {
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
