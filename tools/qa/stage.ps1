$ErrorActionPreference='Stop'
foreach ($folder in "src/LumaPlayer","before/src/LumaPlayer"){
    Copy-Item tools/qa/Strips.cs "$folder/Strips.cs"
    Copy-Item tools/qa/MotionProbe.cs "$folder/MotionProbe.cs"
    $f="$folder/PlayerWindow.cs"
    $code=(Get-Content -Raw $f).Replace("else StartUpdateCheck();","else await ProbeAsync();")
    Set-Content $f $code
    $f="$folder/VideoPointer.cs"
    $code=(Get-Content -Raw $f).Replace('private readonly bool _diagnostic = StartupLog.Diagnostic;', 'private readonly bool _diagnostic = false;')
    $code=$code.Replace('internal Point? DiagnosticPoint', 'internal string DebugShape => $"island={_island} captured={GetCapture()} hidden={_hiddenAt.HasValue} frame={_frame?.Height}"; internal Point? DiagnosticPoint')
    Set-Content $f $code
    $f="$folder/PlaybackOptions.cs"
    $code=(Get-Content -Raw $f).Replace('return devices;', 'devices.Items.Add(Option("Speakers (USB Headset)", false, () => {})); devices.Items.Add(Option("Monitor (High Definition Audio)", false, () => {}));return devices;')
    Set-Content $f $code
}

Copy-Item tools/qa/Lists.cs src/LumaPlayer/Lists.cs
$f="src/LumaPlayer/MotionProbe.cs"
Set-Content $f ((Get-Content $f -Raw).Replace('// NEWTEST','await ListsAsync();'))

$f="src/Luma.Core/UiText.cs"
Set-Content $f ((Get-Content $f -Raw).Replace('if (StartupLog.Diagnostic && test is', 'if (test is'))
