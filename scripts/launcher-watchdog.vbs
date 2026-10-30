' Keep exactly one daiyan launcher resident, forever, with no console window.
'
' Why this exists: the launcher is what injects daiyan.dll into GF2_Exilium.exe. If it is missing -- end-tasked, crashed,
' killed during a test -- the next game start is unpatched and silently reaches the retail updater. A one-shot start at
' logon cannot cover that; this watchdog re-checks every few seconds and re-launches it hidden.
'
' It never starts a second instance (it only acts when the count is zero), so it cannot recreate the duplicate-window
' problem. The scheduled task that runs this file has MultipleInstances=IgnoreNew and no execution time limit, so the
' loop stays single.
'
' The WMI moniker needs doubled backslashes in VBS source; single ones raise 0x80041021 (invalid namespace).

Set sh = CreateObject("WScript.Shell")
Set svc = GetObject("winmgmts:\\.\root\cimv2")
Set fso = CreateObject("Scripting.FileSystemObject")

launcher = "C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe"
logDir = sh.ExpandEnvironmentStrings("%LOCALAPPDATA%") & "\NTRSimulator"
logPath = logDir & "\launcher-watchdog.log"

If Not fso.FolderExists(logDir) Then fso.CreateFolder logDir

' Only one watchdog may run: two of them could each see zero launchers at the same moment and start one each.
If CountWatchdogs() > 1 Then WScript.Quit 0

Do
    If CountByName("launcher.exe") = 0 Then
        sh.Run """" & launcher & """", 0, False
        Log "launcher missing -> started hidden"
    End If
    WScript.Sleep 5000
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
