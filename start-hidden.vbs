' Starts the WhatsappBulk Connector without a window (used by Install.cmd / Windows start-up).
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName) & "\"
node = dir & "node\node.exe"
If Not fso.FileExists(node) Then node = "node"
args = ""
If WScript.Arguments.Count > 0 Then args = " " & WScript.Arguments(0)
CreateObject("WScript.Shell").Run """" & node & """ """ & dir & "connector\src\index.js""" & args, 0, False
