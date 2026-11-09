' Repair launcher coverage for the STANDALONE client only.
'
' The image name is not an identity: Steam's retail build is also GF2_Exilium.exe. Watching by NAME made this
' watchdog start launcher.exe the moment the retail client opened -- and launcher.exe always CreateProcessA's its
' own EXPECTED_TARGET, so the patched standalone client appeared alongside Steam (P478). The absolute image path
' is the discriminator; any other GF2_Exilium.exe is ignored, and said out loud once in the log.
'
' Why repair-only, not always-on: starting launcher.exe while no game is running ALSO starts the game, so an
' always-on watchdog would pop the game by itself (e.g. at logon). This version only acts when OUR client is
' already up and the launcher is missing -- the exact state that produced an unpatched launch.
'
' A resident launcher survives the game closing and re-injects on the next start, which is the normal case: keep
' it running and every close/open is covered. This watchdog is the net for when it is not.
'
' The WMI moniker needs doubled backslashes in VBS source; single ones raise 0x80041021 (invalid namespace).

Set sh = CreateObject("WScript.Shell")
Set svc = GetObject("winmgmts:\\.\root\cimv2")
Set fso = CreateObject("Scripting.FileSystemObject")

launcher = "C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe"
gamePath = "F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium.exe"

logDir = sh.ExpandEnvironmentStrings("%LOCALAPPDATA%") & "\NTRSimulator"
logPath = logDir & "\launcher-watchdog.log"

If Not fso.FolderExists(logDir) Then fso.CreateFolder logDir

' Test hook: cscript launcher-watchdog.vbs /selftest prints what the filter sees and exits.
If WScript.Arguments.Named.Exists("selftest") Then
    ScanGames ours, foreign
    WScript.Echo "standalone=" & ours & "  foreign=" & foreign
    WScript.Quit 0
End If

' Two watchdogs starting in the same instant could each see the other as absent, so settle first and re-check.
WScript.Sleep 3000
If CountWatchdogs() > 1 Then WScript.Quit 0

lastForeign = -1

Do
    ScanGames ours, foreign

    If foreign > 0 And foreign <> lastForeign Then
        Log "ignoring " & foreign & " GF2_Exilium.exe outside the standalone install (Steam client shares the image name)"
    End If
    lastForeign = foreign

    If ours > 0 And CountLaunchers() = 0 Then
        sh.Run """" & launcher & """", 0, False
        Log "standalone client running without launcher -> started launcher hidden"
    End If

    WScript.Sleep 1000
Loop

' Counts the standalone client separately from any other process with the same image name.
Sub ScanGames(ByRef ours, ByRef foreign)
    ours = 0
    foreign = 0

    Set col = svc.ExecQuery("SELECT ExecutablePath FROM Win32_Process WHERE Name='GF2_Exilium.exe'")

    For Each p In col
        path = ""
        On Error Resume Next
        path = p.ExecutablePath
        On Error GoTo 0

        If IsNull(path) Then path = ""

        If Len(path) > 0 And StrComp(path, gamePath, vbTextCompare) = 0 Then
            ours = ours + 1
        Else
            foreign = foreign + 1
        End If
    Next
End Sub

Sub Log(message)
    On Error Resume Next
    Set f = fso.OpenTextFile(logPath, 8, True)
    f.WriteLine Now & "  " & message
    f.Close
End Sub

Function CountWatchdogs()
    Set col = svc.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name='wscript.exe' AND CommandLine LIKE '%launcher-watchdog%'")
    CountWatchdogs = col.Count
End Function

' Exact path, so a foreign launcher.exe cannot suppress ours.
Function CountLaunchers()
    n = 0
    Set col = svc.ExecQuery("SELECT ExecutablePath FROM Win32_Process WHERE Name='launcher.exe'")
    For Each p In col
        path = ""
        On Error Resume Next
        path = p.ExecutablePath
        On Error GoTo 0
        If IsNull(path) Then path = ""
        If Len(path) > 0 And StrComp(path, launcher, vbTextCompare) = 0 Then n = n + 1
    Next
    CountLaunchers = n
End Function
