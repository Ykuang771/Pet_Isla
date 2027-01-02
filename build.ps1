$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$temp = Join-Path $PSScriptRoot ('build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
$exe = Join-Path $temp 'IslaDesktop.exe'
$baker = Join-Path $temp 'IslaMotionBake.exe'
$motions = Join-Path $temp 'motions.pak'
$fontResources = Join-Path $temp 'IslaDesktop.g.resources'
$bakeLog = "$motions.error.txt"
try {
    $resources = [System.Resources.ResourceWriter]::new($fontResources)
    try {
        foreach ($file in 'DMSerifDisplay-Regular.ttf', 'OFL.txt') {
            $stream = [System.IO.File]::OpenRead((Join-Path $PSScriptRoot "fonts/$file"))
            $resources.AddResource("fonts/$($file.ToLowerInvariant())", $stream, $true)
        }
    }
    finally { $resources.Dispose() }
    $base = Join-Path $PSScriptRoot 'art\base.png'
    $poses = Join-Path $PSScriptRoot 'art\poses.png'
    $extra = Join-Path $PSScriptRoot 'art\extra.png'
    $finish = Join-Path $PSScriptRoot 'art\finish.png'
    $walkCycle = Join-Path $PSScriptRoot 'art\walk-cycle.png'
    $patCycle = Join-Path $PSScriptRoot 'art\pat-cycle.png'
    $shyCycle = Join-Path $PSScriptRoot 'art\shy-cycle.png'
    $turnToWalk = Join-Path $PSScriptRoot 'art\turn-to-walk.png'
    $seatCels = Join-Path $PSScriptRoot 'art\seat-cels.png'
    $seatManifest = Join-Path $PSScriptRoot 'art\seat-cels.csv'
    $seatEntry = Join-Path $PSScriptRoot 'art\seat-entry.png'
    $seatEntryManifest = Join-Path $PSScriptRoot 'art\seat-entry.csv'
    $standingIdle = Join-Path $PSScriptRoot 'art\standing-idle-v9.png'
    $standingInhale = Join-Path $PSScriptRoot 'art\standing-inhale-redraw.png'
    $partyRise = Join-Path $PSScriptRoot 'art\party-rise.png'
    $floorRedraw = Join-Path $PSScriptRoot 'art\floor-redraw.png'
    $seatRecline = Join-Path $PSScriptRoot 'art\seat-recline.png'
    $options = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Web.Extensions.dll',
        '/reference:System.Xaml.dll', '/reference:System.IO.Compression.dll',
        "/reference:$framework/WPF/WindowsBase.dll", "/reference:$framework/WPF/PresentationCore.dll",
        "/reference:$framework/WPF/PresentationFramework.dll")
    $sources = @('ArtAndPhysics.cs', 'CodexAppServer.cs', 'CounterModel.cs', 'IdleStage.cs', 'InputCounter.cs', 'IslaDesktop.cs', 'PetMenu.cs', 'CcUsage.cs', 'MotionCodec.cs', 'MotionFrames.cs', 'Planner.cs', 'UsagePanel.cs',
        'SeatArtwork.cs', 'SeatedIdleMotion.cs', 'Celebration.cs', 'SleepMotion.cs', 'SeatedRest.cs', 'VoiceClips.cs', 'WalkCycle.cs', 'PatCycle.cs', 'ShyCycle.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
    $compiler = Join-Path $framework 'csc.exe'
    & $compiler @options '/define:BAKE' "/out:$baker" "/resource:$base,Base.png" "/resource:$poses,Poses.png" "/resource:$extra,Extra.png" "/resource:$finish,Finish.png" "/resource:$walkCycle,WalkCycle.png" "/resource:$patCycle,PatCycle.png" "/resource:$shyCycle,ShyCycle.png" "/resource:$seatCels,SeatCels.png" "/resource:$seatManifest,SeatCels.csv" "/resource:$seatEntry,SeatEntry.png" "/resource:$seatEntryManifest,SeatEntry.csv" "/resource:$turnToWalk,TurnToWalk.png" "/resource:$standingIdle,StandingIdle.png" "/resource:$standingInhale,StandingInhale.png" "/resource:$partyRise,PartyRise.png" "/resource:$floorRedraw,FloorRedraw.png" "/resource:$seatRecline,SeatRecline.png" "/resource:$PSScriptRoot\art\party.png,Party.png" "/resource:$PSScriptRoot\art\party-between.png,PartyBetween.png" "/resource:$PSScriptRoot\art\party-return.png,PartyReturn.png" "/resource:$PSScriptRoot\art\party-bridge.png,PartyBridge.png" "/resource:$PSScriptRoot\art\sleep-tuck.png,SleepTuck.png" @sources
    if ($LASTEXITCODE -ne 0) { throw "Isla animation baker build failed ($LASTEXITCODE)" }
    $process = Start-Process -FilePath $baker -WorkingDirectory $temp -ArgumentList @('--bake-motion', ('"' + $motions + '"')) -WindowStyle Hidden -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        if (Test-Path -LiteralPath $bakeLog) { Get-Content -LiteralPath $bakeLog }
        throw "Isla animation bake failed ($($process.ExitCode))"
    }
    & $compiler @options "/out:$exe" "/resource:$motions,Motions.pak" "/resource:$fontResources,IslaDesktop.g.resources" @sources
    if ($LASTEXITCODE -ne 0) { throw "Isla build failed ($LASTEXITCODE)" }
    $destination = Join-Path $PSScriptRoot 'IslaDesktop.exe'
    if (Test-Path -LiteralPath $destination) { [IO.File]::Replace($exe, $destination, [NullString]::Value) }
    else { [IO.File]::Move($exe, $destination) }
    Get-Item -LiteralPath $destination
}
finally {
    foreach ($item in $exe,$baker,$motions,$fontResources,$bakeLog) { if (Test-Path -LiteralPath $item) { Remove-Item -LiteralPath $item } }
    Remove-Item -LiteralPath $temp
    Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'IslaDesktop.exe~RF*.TMP' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
}
