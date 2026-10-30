' Repair launcher coverage: if the game is running and no daiyan launcher is alive, start one so it injects.
'
' Why repair-only, not always-on: starting launcher.exe while no game is running ALSO starts the game, so an always-on
' watchdog would pop the game by itself (e.g. at logon). This version only acts when GF2_Exilium.exe is already up and
' the launcher is missing -- the exact state that produced an unpatched launch.
'
' A resident launcher survives the game closing and re-injects on the next start, which is the normal case: keep it
' running and every close/open is covered. This watchdog is the net for when it is not.
'
' The WMI moniker needs doubled backslashes in VBS source; single ones raise 0x80041021 (invalid namespace).

Set sh = CreateObject("WScript.Shell")
Set svc = GetObject("winmgmts:\\.\root\cimv2")
Set fso = CreateObject("Scripting.FileSystemObject")

launcher = "C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe"
logDir = sh.ExpandEnvironmentStrings("%LOCALAPPDATA%") & "\NTRSimulator"
logPath = logDir & "\launcher-watchdog.log"

If Not fso.FolderExists(logDir) Then fso.CreateFolder logDir
' Two watchdogs starting in the same instant could each see the other as absent, so settle first and re-check.
WScript.Sleep 3000
If CountWatchdogs() > 1 Then WScript.Quit 0

Do
    If CountByName("GF2_Exilium.exe") > 0 And CountByName("launcher.exe") = 0 Then
        sh.Run """" & launcher & """", 0, False
        Log "game running without launcher -> started launcher hidden"
    End If
    WScript.Sleep 1000
Loop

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

Function CountByName(name)
    Set col = svc.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name='" & name & "'")
    CountByName = col.Count
End Function
