$app = New-Object -ComObject Grafexe.Application
"Visible=" + $app.Visible + " WindowState=" + $app.WindowState + " Docs=" + $app.Documents.Count
foreach($d in $app.Documents){ "  doc " + $d.Name + " hide=" + $d.Hide + " modified=" + $d.Modified }