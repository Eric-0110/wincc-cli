$ErrorActionPreference='Stop'
"PS bitness: " + ([IntPtr]::Size*8) + "  Apartment: " + [Threading.Thread]::CurrentThread.ApartmentState
$app = New-Object -ComObject Grafexe.Application
"Version: " + $app.Version
"IsConnectedToProject: " + $app.IsConnectedToProject
"ProjectName: " + $app.ProjectName
"ProjectType: " + $app.ProjectType
"Visible: " + $app.Visible
"CurrentDataLanguage: " + $app.CurrentDataLanguage
"CurrentDesktopLanguage: " + $app.CurrentDesktopLanguage
"ApplicationDataPath: " + $app.ApplicationDataPath
"Documents.Count: " + $app.Documents.Count
foreach($l in $app.AvailableDataLanguages){ "DataLanguage: " + $l.LanguageID + " " + $l.LanguageName }
