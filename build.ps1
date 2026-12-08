param([string]$OutputDirectory = "$PSScriptRoot\dist")
$ErrorActionPreference = 'Stop'
$source = Get-Item -LiteralPath $PSScriptRoot
$sdk = Join-Path $source '.deps\Microsoft.Web.WebView2.1.0.4314.35'
if (!(Test-Path -LiteralPath "$sdk\lib\net462\Microsoft.Web.WebView2.Core.dll")) {
    $sdk = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.web.webview2\1.0.4314.35'
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath "$sdk\lib\net462\Microsoft.Web.WebView2.Core.dll")) {
    throw 'Missing Microsoft.Web.WebView2 1.0.4314.35. Follow the build instructions in README.md.'
}
$destination = [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetFullPath($OutputDirectory)).FullName
$arguments = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/out:$destination\ModelBench.exe", "/win32manifest:$source\app.manifest",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll',
    "/r:$sdk\lib\net462\Microsoft.Web.WebView2.Core.dll",
    "/r:$sdk\lib\net462\Microsoft.Web.WebView2.WinForms.dll",
    "/resource:$source\index.html,index.html", "/resource:$source\reference.html,reference.html",
    "/resource:$source\ui.css,ui.css", "/resource:$source\ui.js,ui.js",
    "$source\Program.cs", "$source\FloatingBall.cs", "$source\BenchApi.cs", "$source\SelfCheck.cs",
    "$source\McpServer.cs", "$source\McpSettings.cs"
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "csc exited with status $LASTEXITCODE" }
Copy-Item -LiteralPath "$sdk\lib\net462\Microsoft.Web.WebView2.Core.dll","$sdk\lib\net462\Microsoft.Web.WebView2.WinForms.dll","$sdk\runtimes\win-x64\native\WebView2Loader.dll" -Destination $destination -Force
Copy-Item -LiteralPath "$sdk\LICENSE.txt" -Destination "$destination\Microsoft.Web.WebView2-LICENSE.txt" -Force
Copy-Item -LiteralPath "$sdk\NOTICE.txt" -Destination "$destination\Microsoft.Web.WebView2-NOTICE.txt" -Force
Get-Item -LiteralPath "$destination\ModelBench.exe"
