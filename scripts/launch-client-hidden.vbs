' Ensure exactly ONE daiyan launcher is resident, started with no console window.
'
' launcher.exe is console-subsystem, so Start-Process -WindowStyle Minimized still leaves a taskbar window;
' WshShell.Run window style 0 sets SW_HIDE and hides it for real.
'
' The rule is START ONLY IF NONE IS RUNNING (not kill-then-start). Kill-then-start works from an interactive
' shell but not from the scheduled task, whose taskkill cannot reach a session-1 process -- which is how the
' task run ended up adding a second instance. Never starting a second one is the property that actually matters.
'
' The WMI moniker needs doubled backslashes in source; single ones raise 0x80041021 (invalid namespace).

Set sh = CreateObject("WScript.Shell")
Set svc = GetObject("winmgmts:\\.\root\cimv2")

launcher = "C:\Personal Programs\NTRSimulator-main\daiyan-patcher-0.2.0\target\release\launcher.exe"

If CountLaunchers() > 0 Then
    WScript.Quit 0
End If

sh.Run """" & launcher & """", 0, False

Function CountLaunchers()
    Set col = svc.ExecQuery("SELECT ProcessId FROM Win32_Process WHERE Name='launcher.exe'")
    CountLaunchers = col.Count
End Function
