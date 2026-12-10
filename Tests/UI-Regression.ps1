# Offline regression checks. No authentication or router request is performed.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\X28Switch.cs'))
$source = $source.Replace('Shown += async delegate { if (remember.Checked && password.Text.Length > 0) await Connect(); };', '')
Add-Type -TypeDefinition $source -ReferencedAssemblies System, System.Core, System.Windows.Forms, System.Drawing, System.Net.Http, System.Web.Extensions, System.Security
[System.Windows.Forms.Application]::EnableVisualStyles()
$form = New-Object X28Switch.MainForm
$form.ShowInTaskbar = $false
$form.Opacity = 0
$form.Show()
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$kind = $form.GetType()
$buttons = @('mci','irancell','rightel','automatic') | ForEach-Object { $kind.GetField($_,$flags).GetValue($form) }
$update = $kind.GetMethod('UpdateSelectionButtons',$flags)
$stateField = $kind.GetField('last',$flags)
$blue = [Drawing.Color]::FromArgb(22,83,155).ToArgb()
$cases = @(
    @{ Raw="+COPS: 0,2,'43235',7"; Active='Automatic (active)' },
    @{ Raw="+COPS: 0,2,'43211',13"; Active='Automatic (active)' },
    @{ Raw="+COPS: 0,2,'43220',7"; Active='Automatic (active)' },
    @{ Raw="+COPS: 1,2,'43211',13"; Active='MCI (active)' },
    @{ Raw="+COPS: 1,2,'43235',7"; Active='Irancell (active)' },
    @{ Raw="+COPS: 1,2,'43220',7"; Active='Rightel (active)' },
    @{ Raw="+COPS: 1,0,'RighTel',7"; Active='Rightel (active)' },
    @{ Raw='+COPS: 0'; Active='Automatic (active)' },
    @{ Raw="+COPS: 4,2,'43211',13"; Active=$null },
    @{ Raw=$null; Active=$null }
)
try {
    foreach ($case in $cases) {
        foreach ($button in $buttons) { $button.Enabled = $true }
        $state = if ($case.Raw) { [X28Switch.OperatorState]::Parse($case.Raw) } else { $null }
        $stateField.SetValue($form,$state)
        $update.Invoke($form,@()) | Out-Null
        $active = @($buttons | Where-Object { $_.BackColor.ToArgb() -eq $blue })
        if ($case.Active) {
            if ($active.Count -ne 1 -or $active[0].Text -ne $case.Active) { throw "Incorrect highlight: $($case.Raw)" }
        } elseif ($active.Count -ne 0) { throw 'An unknown selection must not highlight a button.' }
    }
    $stateField.SetValue($form,[X28Switch.OperatorState]::Parse("+COPS: 0,2,'43235',7"))
    foreach ($button in $buttons) { $button.Enabled = $false }
    $update.Invoke($form,@()) | Out-Null
    if (@($buttons | Where-Object { $_.BackColor.ToArgb() -eq $blue }).Count -ne 0) { throw 'Busy controls must not show an active highlight.' }
    Write-Output 'PASS: automatic on all three carriers, all manual carriers, Rightel name parsing, unregistered auto, unknown mode, missing state, busy controls.'
} finally { $form.Dispose() }
