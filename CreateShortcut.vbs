Set shell = CreateObject("WScript.Shell")
Set shortcut = shell.CreateShortcut(shell.SpecialFolders("Programs") & "\GameLagDoctor.lnk")
shortcut.TargetPath = WScript.Arguments(0)
shortcut.WorkingDirectory = CreateObject("Scripting.FileSystemObject").GetParentFolderName(WScript.Arguments(0))
shortcut.Description = "GameLagDoctor"
shortcut.Save
