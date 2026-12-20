param([string]$OutputDirectory = "dist")
$ErrorActionPreference = 'Stop'
$exe = Join-Path (Join-Path $PSScriptRoot $OutputDirectory) 'winCopy.exe'
$result = Start-Process -FilePath $exe -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
Get-Content -LiteralPath (Join-Path (Join-Path $PSScriptRoot $OutputDirectory) 'self-test-result.txt')
if ($result.ExitCode -ne 0) { throw 'Self tests failed.' }
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$assembly = [Reflection.Assembly]::LoadFrom($exe)
[System.Windows.Forms.Application]::EnableVisualStyles()
$main = New-Object WinCopy.MainWindow($false)
try {
    $flags = [Reflection.BindingFlags]"Instance,NonPublic"; $main.GetType().GetField("storageBlocked", $flags).SetValue($main, $true); $demo = New-Object WinCopy.Database; $demo.Hotkey = "J"; $examples = @(
        @("周五下午三点，和设计组一起过一下新版原型。","WeChat"),
        @("https://github.com/Alexei-xie/winCopy","Edge"),
        @("春日影展 · 视觉方案.pdf","Explorer"),
        @("收到，我整理好后发到群里。","WeChat"),
        @("品牌主色  #5B56E0","Figma"),
        @("Coffee & Code","Notes")
    )
    foreach ($entry in $examples) {
        $clip = New-Object WinCopy.Clip
        $clip.Text = $entry[0]
        $clip.Source = $entry[1]
        $clip.Created = [DateTime]::Now.AddMinutes(-8 * $demo.Items.Count)
        if ($clip.Source -eq "Explorer") { $clip.Kind = "文件"; $clip.Files = @($clip.Text) }
        $clip.Pinned = $clip.Source -eq "Edge"
        $demo.Items.Add($clip)
    }
    $main.GetType().GetField("db", $flags).SetValue($main, $demo); $main.GetType().GetMethod("RefreshItems", $flags).Invoke($main, @()); $main.Show(); [System.Windows.Forms.Application]::DoEvents()
    if ($main.Width -ne 480 -or $main.FormBorderStyle -ne "None" -or $main.ShowInTaskbar) { throw "Popup geometry regression" }
    $bitmap = New-Object System.Drawing.Bitmap($main.Width, $main.Height)
    $main.DrawToBitmap($bitmap, (New-Object System.Drawing.Rectangle(0, 0, $main.Width, $main.Height)))
    $bitmap.Save((Join-Path (Join-Path $PSScriptRoot $OutputDirectory) 'preview.png'))
    $bitmap.Dispose()
    $database = New-Object WinCopy.Database
    $settings = New-Object WinCopy.SettingsDialog($database)
    try {
        $settings.Show(); [System.Windows.Forms.Application]::DoEvents()
        $bitmap = New-Object System.Drawing.Bitmap($settings.Width, $settings.Height)
        $settings.DrawToBitmap($bitmap, (New-Object System.Drawing.Rectangle(0, 0, $settings.Width, $settings.Height)))
        $bitmap.Save((Join-Path (Join-Path $PSScriptRoot $OutputDirectory) 'settings-preview.png'))
        $bitmap.Dispose()
        $pathField = $settings.GetType().GetField('storagePath', [Reflection.BindingFlags]'Instance,NonPublic').GetValue($settings)
        $settings.ShowSection("存储"); $scroll = $pathField.Parent; while (-not $scroll.AutoScroll) { $scroll = $scroll.Parent }
        $scroll.ScrollControlIntoView($pathField.Parent)
        [System.Windows.Forms.Application]::DoEvents()
        $bitmap = New-Object System.Drawing.Bitmap($settings.Width, $settings.Height)
        $settings.DrawToBitmap($bitmap, (New-Object System.Drawing.Rectangle(0, 0, $settings.Width, $settings.Height)))
        $bitmap.Save((Join-Path (Join-Path $PSScriptRoot $OutputDirectory) 'storage-settings-preview.png'))
        $bitmap.Dispose()
    } finally { $settings.Dispose() }
    Write-Output 'PASS: main window and settings construction / render.'
} finally {
    $flags = [Reflection.BindingFlags]'Instance,NonPublic'
    $main.GetType().GetField('quitting', $flags).SetValue($main, $true)
    $main.Close()
    $main.Dispose()
}
