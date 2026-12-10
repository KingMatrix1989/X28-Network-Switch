$ErrorActionPreference = 'Stop'
try {
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security
    $source = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'X28Switch.cs'), [System.Text.Encoding]::UTF8)
    $buildDirectory = Join-Path $env:LOCALAPPDATA 'X28NetworkSwitch\build'
    [IO.Directory]::CreateDirectory($buildDirectory) | Out-Null
    $executable = Join-Path $buildDirectory ('X28Switch-' + [Guid]::NewGuid().ToString('N') + '.exe')
    Add-Type -TypeDefinition $source -ReferencedAssemblies System, System.Core, System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security -OutputAssembly $executable -OutputType WindowsApplication
    Start-Process -FilePath $executable -WindowStyle Normal -Wait
    Remove-Item -LiteralPath $executable -ErrorAction SilentlyContinue
} catch {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show($_.Exception.Message, 'X28 startup error') | Out-Null
    exit 1
}
