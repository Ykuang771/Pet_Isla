param(
    [Parameter(Mandatory)] [string] $SourceWav,
    [Parameter(Mandatory)] [string] $SegmentsJson,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $SourceUrl = ''
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceWav).ProviderPath
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Output already exists: $output" }
$segments = @(Get-Content -LiteralPath $SegmentsJson -Raw -Encoding UTF8 | ConvertFrom-Json)
if ($segments.Count -eq 0) { throw 'The segment list is empty.' }

function Read-ChunkId([IO.BinaryReader] $Reader) {
    [Text.Encoding]::ASCII.GetString($Reader.ReadBytes(4))
}

$stream = [IO.File]::OpenRead($source)
$reader = [IO.BinaryReader]::new($stream)
try {
    if ((Read-ChunkId $reader) -ne 'RIFF') { throw 'Expected a RIFF WAV file.' }
    $null = $reader.ReadUInt32()
    if ((Read-ChunkId $reader) -ne 'WAVE') { throw 'Expected a WAVE stream.' }
    $format = $null
    $dataStart = -1L
    while ($stream.Position + 8 -le $stream.Length) {
        $kind = Read-ChunkId $reader
        $length = [long]$reader.ReadUInt32()
        $begin = $stream.Position
        if ($begin + $length -gt $stream.Length) { throw "Truncated WAV chunk: $kind" }
        if ($kind -eq 'fmt ' -and $length -ge 16) { $format = $reader.ReadBytes(16) }
        if ($kind -eq 'data' -and $dataStart -lt 0) { $dataStart = $begin; $dataLength = $length }
        if ($null -ne $format -and $dataStart -ge 0) { break }
        $stream.Position = $begin + $length + ($length % 2)
    }
    if ($null -eq $format -or $dataStart -lt 0 -or [BitConverter]::ToUInt16($format, 0) -ne 1 -or
        [BitConverter]::ToUInt16($format, 14) -ne 16) { throw 'Supply a 16-bit integer PCM WAV that contains audio data.' }
    $sampleRate = [BitConverter]::ToUInt32($format, 4)
    $frameBytes = [BitConverter]::ToUInt16($format, 12)
    if ($sampleRate -eq 0 -or $frameBytes -eq 0 -or $dataLength % $frameBytes -ne 0) { throw 'Invalid WAV sample format.' }
    $available = $dataLength / $frameBytes
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($clip in $segments) {
        if ($clip.id -notmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$' -or -not $seen.Add([string]$clip.id)) { throw "Invalid or repeated clip ID: $($clip.id)" }
        if ($clip.cue -and $clip.cue -notin @('touch','pat','tea','biscuit','alarm','focus')) { throw "Unknown desktop cue: $($clip.cue)" }
        if ($clip.text -match '[|\r\n]') { throw "Transcript contains unsupported separators: $($clip.id)" }
        if ($null -eq $clip.start -or $null -eq $clip.end) { throw "Missing time range: $($clip.id)" }
        $from = [long][Math]::Floor([double]$clip.start * $sampleRate)
        $until = [long][Math]::Ceiling([double]$clip.end * $sampleRate)
        if ($from -lt 0 -or $until -le $from -or $until -gt $available) { throw "Invalid time range: $($clip.id)" }
    }

    New-Item -ItemType Directory -Path (Join-Path $output 'clips'),(Join-Path $output 'desktop') | Out-Null
    $annotations = [Collections.Generic.List[string]]::new()
    $catalog = foreach ($clip in $segments) {
        $from = [long][Math]::Floor([double]$clip.start * $sampleRate)
        $until = [long][Math]::Ceiling([double]$clip.end * $sampleRate)
        $bytes = [long](($until - $from) * $frameBytes)
        $wav = Join-Path (Join-Path $output 'clips') ($clip.id + '.wav')
        $stream.Position = $dataStart + $from * $frameBytes
        $writer = [IO.BinaryWriter]::new([IO.File]::Create($wav))
        try {
            $writer.Write([Text.Encoding]::ASCII.GetBytes('RIFF'))
            $writer.Write([uint32](36 + $bytes))
            $writer.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
            $writer.Write([uint32]16)
            $writer.Write($format)
            $writer.Write([Text.Encoding]::ASCII.GetBytes('data'))
            $writer.Write([uint32]$bytes)
            while ($bytes -gt 0) {
                $block = $reader.ReadBytes([int][Math]::Min($bytes, 65536))
                if ($block.Length -eq 0) { throw "Unexpected end of audio: $($clip.id)" }
                $writer.Write($block)
                $bytes -= $block.Length
            }
        }
        finally { $writer.Dispose() }
        if ($clip.cue) { Copy-Item -LiteralPath $wav -Destination (Join-Path (Join-Path $output 'desktop') ($clip.cue + '-' + $clip.id + '.wav')) }
        if (-not [string]::IsNullOrWhiteSpace([string]$clip.text)) { $annotations.Add("$wav|isla|ja|$($clip.text.Trim())") }
        [ordered]@{ id = $clip.id; start = $clip.start; end = $clip.end; cue = $clip.cue; text = $clip.text; file = "clips/$($clip.id).wav" }
    }
    $utf8 = [Text.UTF8Encoding]::new($false)
    [IO.File]::WriteAllLines((Join-Path $output 'isla-ja.list'), $annotations, $utf8)
    $metadata = [ordered]@{ source = [IO.Path]::GetFileName($source); sourceUrl = $SourceUrl; sampleRate = $sampleRate; segments = @($catalog) }
    [IO.File]::WriteAllText((Join-Path $output 'catalog.json'), ($metadata | ConvertTo-Json -Depth 5), $utf8)
    Get-Item -LiteralPath $output
}
finally { $reader.Dispose() }
