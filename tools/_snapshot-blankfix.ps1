param()
$ErrorActionPreference='Stop'
$bak = 'C:\DSH工作区\掌机中控\.backup\20261212-0327-blank-fix'
New-Item -ItemType Directory -Force -Path $bak | Out-Null
Copy-Item 'C:\DSH工作区\掌机中控\src\MaxTool.App\WebUI\app.js'      "$bak\app.js"      -Force
Copy-Item 'C:\DSH工作区\掌机中控\src\MaxTool.App\WebUI\styles.css'  "$bak\styles.css"  -Force
Copy-Item 'C:\DSH工作区\掌机中控\src\MaxTool.App\WebUI\index.html'  "$bak\index.html"  -Force
"backup -> $bak"
Get-ChildItem $bak | Select-Object Name,Length | Format-Table -AutoSize
