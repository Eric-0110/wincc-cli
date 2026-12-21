$app = New-Object -ComObject Grafexe.Application
"Connected=" + $app.IsConnectedToProject + " Project=" + $app.ProjectName + " Visible=" + $app.Visible + " DataLanguage=" + $app.CurrentDataLanguage
foreach($d in $app.Documents){ "Open document: " + $d.Name + " hide=" + $d.Hide + " modified=" + $d.Modified }