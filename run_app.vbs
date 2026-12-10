' FinanceApp - inicia o launcher de staging sem janela de console.
' O caminho e relativo a esta pasta, entao funciona em qualquer maquina/clone.
Set fso = CreateObject("Scripting.FileSystemObject")
Set WshShell = CreateObject("WScript.Shell")
here = fso.GetParentFolderName(WScript.ScriptFullName)
launcher = fso.BuildPath(here, "tools\desktop\Start-FinanceAppStaging.ps1")
WshShell.Run "powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & launcher & """", 0, False
