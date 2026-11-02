Add-Type -AssemblyName PresentationFramework
$path = "d:\PhânTích& Update\HPCE_Markup_Consolidator\MainWindow.xaml"
$fs = [System.IO.File]::OpenRead($path)
try {
    $win = [System.Windows.Markup.XamlReader]::Load($fs)
    Write-Output "SUCCESS: XAML LOADED 100% CLEANLY BY WPF XAMLREADER!"
} catch {
    Write-Output "ERROR: $($_.Exception.ToString())"
} finally {
    $fs.Close()
}
