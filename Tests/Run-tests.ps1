$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security
$source=[IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\X28Switch.cs'))
$tests=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'ApiTests.cs'))
Add-Type -TypeDefinition ($source + [Environment]::NewLine + $tests) -ReferencedAssemblies System, System.Core, System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security
$task=[ApiTests]::Run()
$task.GetAwaiter().GetResult()
