param([switch]$SmokeTest, [switch]$RoutingTest, [switch]$HealthTest)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Windows.Forms,System.Drawing
if (-not ('SplitWireNative.ClientIdentity' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'ClientIdentity.cs')
}
. (Join-Path $PSScriptRoot 'Runtime.ps1')
$runtime=Get-SplitWireRuntime
New-Item -ItemType Directory -Path $runtime -Force|Out-Null
$settingsPath=Join-Path $runtime $(if($SmokeTest){'smoke-settings.json'}else{'user-settings.json'})
$script:settings=@{
    connectionMode='wifi'
    adbPath=''
    ssid='DIRECT-AL-AkisLink'
    phoneAddress='192.168.49.1'
    port=1080
    interfaceAlias='Auto'
    ipv6=$false
    dnsPreset='cloudflare'
    customDohUrl=''
    mtu=1400
    bypassLan=$true
    blockQuic=$false
    dataSaver=$false
    bypassApps=''
    language=$(if([Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -eq 'tr'){'tr'}else{'en'})
    minimizeToTray=$true
    theme='system'
}
$script:loadWarning=$false
if(-not $SmokeTest -and (Test-Path -LiteralPath $settingsPath)){
    try{$saved=Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8|ConvertFrom-Json;foreach($key in @($script:settings.Keys)){if($null -ne $saved.$key){$script:settings[$key]=$saved.$key}}}catch{$script:loadWarning=$true}
}
if($script:settings.language -notin @('en','tr')){$script:settings.language='en'}
if($script:settings.connectionMode -notin @('wifi','usb')){$script:settings.connectionMode='wifi'}
if($script:settings.dnsPreset -notin @('cloudflare','google','quad9','adguard','udp','custom')){$script:settings.dnsPreset='cloudflare'}
if([int]$script:settings.mtu -lt 1280 -or [int]$script:settings.mtu -gt 1500){$script:settings.mtu=1400}
function Save-Settings {[SplitWireNative.ClientIdentity]::SaveTextAtomic($settingsPath,($script:settings|ConvertTo-Json))}
function T([string]$en,[string]$tr){if($script:settings.language -eq 'tr'){$tr.Replace('\n',"`n")}else{$en.Replace('\n',"`n")}}
function Format-ByteSize([long]$bytes){
    if($bytes -lt 0){$bytes=0}
    if($bytes -lt 1024){return "$bytes B"}
    if($bytes -lt 1048576){return ('{0:N1} KB' -f ($bytes/1024.0))}
    if($bytes -lt 1073741824){return ('{0:N1} MB' -f ($bytes/1048576.0))}
    return ('{0:N2} GB' -f ($bytes/1073741824.0))
}
function Validate-BypassApps([string]$raw){
    if([string]::IsNullOrWhiteSpace($raw)){return ''}
    $clean=[Collections.Generic.List[string]]::new();$seen=@{}
    foreach($part in ($raw -split '[,;\r\n]+')){
        $item=$part.Trim()
        if([string]::IsNullOrWhiteSpace($item)){continue}
        if($item -match '[\\/:*?"<>|]' -or $item -match '^\.\.' -or $item -notmatch '^[A-Za-z0-9._ -]{1,80}$'){throw 'BYPASS_APPS_INVALID'}
        if($item -notmatch '\.[A-Za-z0-9]{1,8}$'){$item="$item.exe"}
        $k=$item.ToLowerInvariant()
        if(-not $seen.ContainsKey($k)){$seen[$k]=$true;$clean.Add($item)}
    }
    return ($clean -join ', ')
}
[xml]$layout=@"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Title="AkisLink" Width="960" Height="740" MinWidth="860" MinHeight="640" WindowStartupLocation="CenterScreen" WindowStyle="None" AllowsTransparency="True" Background="Transparent" ResizeMode="CanResizeWithGrip" FontFamily="Segoe UI" FontSize="14" Foreground="{DynamicResource Ink}">
<Window.Resources>
<SolidColorBrush x:Key="Canvas" Color="#101722"/><SolidColorBrush x:Key="Surface" Color="#192333"/><SolidColorBrush x:Key="Field" Color="#111C2C"/><SolidColorBrush x:Key="Ink" Color="#EDF4FF"/><SolidColorBrush x:Key="Muted" Color="#ABC0D8"/><SolidColorBrush x:Key="Line" Color="#2A3B50"/>
<Style TargetType="TextBlock"><Setter Property="TextWrapping" Value="Wrap"/><Setter Property="Margin" Value="0,4,0,10"/></Style>
<Style TargetType="Button"><Setter Property="Background" Value="{DynamicResource Surface}"/><Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="BorderBrush" Value="{DynamicResource Line}"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="16,10"/><Setter Property="Margin" Value="0,4,8,4"/><Setter Property="Cursor" Value="Hand"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="shell" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="9" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="shell" Property="Opacity" Value="0.8"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter TargetName="shell" Property="Opacity" Value="0.45"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="shell" Property="BorderBrush" Value="#36CFF0"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType="TextBox"><Setter Property="Background" Value="{DynamicResource Field}"/><Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="CaretBrush" Value="{DynamicResource Ink}"/><Setter Property="BorderBrush" Value="{DynamicResource Line}"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="12,9"/><Setter Property="Margin" Value="0,0,0,8"/><Setter Property="SelectionBrush" Value="#278BC7"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox"><Border CornerRadius="8" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}"><ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"/></Border></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType="ComboBox">
<Setter Property="Background" Value="{DynamicResource Field}"/>
<Setter Property="Foreground" Value="{DynamicResource Ink}"/>
<Setter Property="BorderBrush" Value="{DynamicResource Line}"/>
<Setter Property="BorderThickness" Value="1"/>
<Setter Property="Padding" Value="12,9"/>
<Setter Property="Margin" Value="0,0,0,8"/>
<Setter Property="Template">
<Setter.Value>
<ControlTemplate TargetType="ComboBox">
<Grid>
<ToggleButton Name="ToggleButton" Focusable="False" IsChecked="{Binding Path=IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}" ClickMode="Press" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
<ToggleButton.Template>
<ControlTemplate TargetType="ToggleButton">
<Border CornerRadius="8" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}">
<Grid><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="32"/></Grid.ColumnDefinitions>
<Path Grid.Column="1" HorizontalAlignment="Center" VerticalAlignment="Center" Data="M 0 0 L 5 5 L 10 0 Z" Fill="{DynamicResource Muted}"/>
</Grid>
</Border>
</ControlTemplate>
</ToggleButton.Template>
</ToggleButton>
<ContentPresenter Name="ContentSite" IsHitTestVisible="False" Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}" Margin="12,9,32,9" VerticalAlignment="Center" HorizontalAlignment="Left"/>
<TextBox x:Name="PART_EditableTextBox" Style="{x:Null}" HorizontalAlignment="Stretch" VerticalAlignment="Center" Margin="10,7,32,7" Focusable="True" Background="Transparent" Foreground="{DynamicResource Ink}" CaretBrush="{DynamicResource Ink}" BorderThickness="0" Visibility="Hidden" IsReadOnly="{TemplateBinding IsReadOnly}"/>
<Popup Name="Popup" Placement="Bottom" IsOpen="{TemplateBinding IsDropDownOpen}" AllowsTransparency="True" Focusable="False" PopupAnimation="Slide">
<Grid Name="DropDown" SnapsToDevicePixels="True" MinWidth="{TemplateBinding ActualWidth}" MaxHeight="{TemplateBinding MaxDropDownHeight}">
<Border x:Name="DropDownBorder" Background="{DynamicResource Surface}" BorderThickness="1" BorderBrush="{DynamicResource Line}" CornerRadius="8" Margin="0,4,0,0">
<ScrollViewer Margin="4,6,4,6" SnapsToDevicePixels="True"><StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Contained"/></ScrollViewer>
</Border>
</Grid>
</Popup>
</Grid>
<ControlTemplate.Triggers>
<Trigger Property="IsEditable" Value="True">
<Setter Property="IsTabStop" Value="False"/>
<Setter TargetName="PART_EditableTextBox" Property="Visibility" Value="Visible"/>
<Setter TargetName="ContentSite" Property="Visibility" Value="Hidden"/>
</Trigger>
<Trigger Property="IsEnabled" Value="False">
<Setter Property="Opacity" Value="0.45"/>
</Trigger>
</ControlTemplate.Triggers>
</ControlTemplate>
</Setter.Value>
</Setter>
</Style>
<Style TargetType="ComboBoxItem">
<Setter Property="Background" Value="Transparent"/>
<Setter Property="Foreground" Value="{DynamicResource Ink}"/>
<Setter Property="Padding" Value="10,7"/>
<Setter Property="Template">
<Setter.Value>
<ControlTemplate TargetType="ComboBoxItem">
<Border x:Name="itemBorder" Background="{TemplateBinding Background}" CornerRadius="6" Padding="{TemplateBinding Padding}">
<ContentPresenter/>
</Border>
<ControlTemplate.Triggers>
<Trigger Property="IsHighlighted" Value="True"><Setter TargetName="itemBorder" Property="Background" Value="{DynamicResource Field}"/></Trigger>
<Trigger Property="IsSelected" Value="True"><Setter TargetName="itemBorder" Property="Background" Value="#1F3B5C"/></Trigger>
</ControlTemplate.Triggers>
</ControlTemplate>
</Setter.Value>
</Setter>
</Style>
<Style TargetType="ScrollBar"><Setter Property="Width" Value="8"/><Setter Property="Margin" Value="8,0,0,0"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar"><Track x:Name="PART_Track" IsDirectionReversed="True"><Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="{DynamicResource Line}" CornerRadius="4"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton></Track></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType="CheckBox"><Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="Margin" Value="0,8,0,12"/></Style>
</Window.Resources>
<Border Background="{DynamicResource Canvas}" BorderBrush="{DynamicResource Line}" BorderThickness="1" CornerRadius="18" Padding="1">
<Grid><Grid.RowDefinitions><RowDefinition Height="86"/><RowDefinition Height="*"/></Grid.RowDefinitions>
<Border x:Name="Header" Padding="24,16,16,12" BorderBrush="{DynamicResource Line}" BorderThickness="0,0,0,1"><Grid><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
<StackPanel Orientation="Horizontal"><Image x:Name="Brand" Width="44" Height="44" Margin="0,0,14,0"/><StackPanel><TextBlock Text="AkisLink" FontSize="25" FontWeight="SemiBold" Margin="0"/><TextBlock x:Name="Tagline" Foreground="{DynamicResource Muted}" FontSize="12" Margin="0,2,0,0"/></StackPanel></StackPanel>
<StackPanel Grid.Column="1" Orientation="Horizontal" VerticalAlignment="Center"><Button x:Name="English" Content="English" Padding="12,7"/><Button x:Name="Turkish" Content="Türkçe" Padding="12,7"/><Button x:Name="MinimizeWindow" Content="−" ToolTip="Minimize / Küçült" Padding="12,7"/><Button x:Name="CloseWindow" Content="×" ToolTip="Close / Kapat" Padding="12,7"/></StackPanel>
</Grid></Border>
<Grid Grid.Row="1"><Grid.ColumnDefinitions><ColumnDefinition Width="192"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
<Border BorderBrush="{DynamicResource Line}" BorderThickness="0,0,1,0" Padding="18,24,10,20"><DockPanel><TextBlock x:Name="Version" DockPanel.Dock="Bottom" Foreground="{DynamicResource Muted}" FontSize="11"/><StackPanel x:Name="Navigation"/></DockPanel></Border>
<Grid Grid.Column="1" Margin="28,22,28,18"><Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions><ScrollViewer x:Name="PageHost" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled"/><TextBlock x:Name="Message" Grid.Row="1" Foreground="#F4AB79" Margin="0,12,0,0"/></Grid>
</Grid></Grid></Border></Window>
"@
$reader=[Xml.XmlNodeReader]::new($layout);$form=[Windows.Markup.XamlReader]::Load($reader)
$nav=$form.FindName('Navigation');$pageHost=$form.FindName('PageHost');$validation=$form.FindName('Message')
$langEn=$form.FindName('English');$langTr=$form.FindName('Turkish')
$brandPath=Join-Path $PSScriptRoot 'assets/akislink.png'
$form.FindName('Brand').Source=[Windows.Media.Imaging.BitmapImage]::new([Uri]::new($brandPath))
$form.Icon=[Windows.Media.Imaging.BitmapImage]::new([Uri]::new($brandPath))
$form.FindName('Version').Text=(Get-SplitWireVersion)+"`nWindows x64"
$script:translations=[Collections.Generic.List[object]]::new()
function Translate($control,[string]$en,[string]$tr){$property=if($control -is [Windows.Controls.TextBlock]){'Text'}else{'Content'};$control.$property=T $en $tr;$script:translations.Add(@($control,$en,$tr,$property))}
function Label($parent,$en,$tr,$height=36,$size=14){$c=[Windows.Controls.TextBlock]::new();$c.FontSize=$size;Translate $c $en $tr;$parent.Children.Add($c)|Out-Null;return $c}
function Button($parent,$en,$tr,$width=0){$c=[Windows.Controls.Button]::new();$c.HorizontalAlignment='Left';if($width){$c.MinWidth=$width};Translate $c $en $tr;$parent.Children.Add($c)|Out-Null;return $c}
function Row($parent){$c=[Windows.Controls.StackPanel]::new();$c.Orientation='Horizontal';$parent.Children.Add($c)|Out-Null;return $c}
function TextField($parent,$value){$c=[Windows.Controls.TextBox]::new();$c.Text=$value;$parent.Children.Add($c)|Out-Null;return $c}
function Check($parent,$en,$tr,$value){$c=[Windows.Controls.CheckBox]::new();$c.IsChecked=$value;Translate $c $en $tr;$parent.Children.Add($c)|Out-Null;return $c}
function Card($parent){$border=[Windows.Controls.Border]::new();$border.SetResourceReference([Windows.Controls.Border]::BackgroundProperty,'Surface');$border.CornerRadius=12;$border.Padding=18;$border.Margin='0,4,0,16';$panel=[Windows.Controls.StackPanel]::new();$border.Child=$panel;$parent.Children.Add($border)|Out-Null;return $panel}
$script:pages=[Collections.Generic.List[object]]::new();$script:navButtons=[Collections.Generic.List[object]]::new()
function Page($en,$tr){$panel=[Windows.Controls.StackPanel]::new();$index=$script:pages.Count;$script:pages.Add($panel);$b=Button $nav $en $tr 154;$b.HorizontalAlignment='Stretch';$b.HorizontalContentAlignment='Left';$b.Tag=$index;$b.Add_Click({param($sender,$event) Show-Page ([int]$sender.Tag)});$script:navButtons.Add($b);return $panel}
function Show-Page([int]$index){$script:pageIndex=$index;$pageHost.Content=$script:pages[$index];foreach($b in $script:navButtons){$b.BorderBrush=if([int]$b.Tag -eq $index){[Windows.Media.BrushConverter]::new().ConvertFromString('#31BDE6')}else{$form.Resources['Line']}}}
$homePage=Page 'Connection' 'Bağlantı';$settingsPage=Page 'Settings' 'Ayarlar';$help=Page 'Guide' 'Rehber';$diagnosticPage=Page 'Diagnostics' 'Tanılama'
$null=Label $homePage 'Your phone. Your connection.' 'Telefonunuz. Bağlantınız.' 40 27
$hero=Card $homePage
$status=Label $hero '' '' 42 22
$hint=Label $hero '' '' 65 14
$telemetry=Label $hero '' '' 28 13;$telemetry.SetResourceReference([Windows.Controls.TextBlock]::ForegroundProperty,'Muted');$telemetry.Visibility='Collapsed'
$modeRow=Row $hero
$wifiModeBtn=Button $modeRow 'Wi-Fi Hotspot' 'Wi-Fi Erişim Noktası' 150
$usbModeBtn=Button $modeRow 'USB Cable (TCP + UDP)' 'USB Kablo (TCP + UDP)' 180
$wifiFieldsPanel=[Windows.Controls.StackPanel]::new();$hero.Children.Add($wifiFieldsPanel)|Out-Null
$null=Label $wifiFieldsPanel 'Phone Wi-Fi network' 'Telefon Wi-Fi ağı' 28 12
$network=TextField $wifiFieldsPanel $script:settings.ssid
$usbNotice=Label $hero 'USB Cable mode shares full browsing, voice, and gaming over a phone cable while charging (requires USB debugging and adb).' 'USB Kablo modu şarj ederken tek kablo üzerinden tam gezinme, ses ve oyun paylaşır (USB hata ayıklama ve adb gerekir).' 44 12
$action=Button $hero 'Connect' 'Bağlan' 210;$action.Background=[Windows.Media.BrushConverter]::new().ConvertFromString('#1277C7');$action.Foreground=[Windows.Media.Brushes]::White
$row=Row $homePage;$wifi=Button $row 'Open Wi-Fi' 'Wi-Fi aç';$detectWifi=Button $row 'Detect Wi-Fi' 'Wi-Fi algıla';$check=Button $row 'Check internet' 'İnterneti kontrol et'
$health=Label $homePage '' '' 60
$presetCard=Card $homePage
$null=Label $presetCard 'Choose a preset on your phone' 'Telefonda bir ön ayar seçin' 30 17
$null=Label $presetCard 'Default • mobile forwarding, DPI bypass off.\nDefault + DPI Bypass • adds the tested OOB method for restricted platforms.\nSmart Auto-Bypass • connects directly first and enables OOB only when blocked.\nCustom • tune methods or run the carrier strategy tester on your phone.' 'Varsayılan • mobil iletim, DPI engel aşma kapalı.\nVarsayılan + DPI engel aşma • kısıtlı platformlar için test edilmiş OOB yöntemini ekler.\nAkıllı Otomatik Engel Aşma • önce doğrudan bağlanır, yalnızca engelde OOB açar.\nÖzel • telefonda yöntemleri ayarlayın veya operatör testini çalıştırın.' 115
$null=Label $homePage 'Closing hides the app in the tray. Disconnect stops routing.' 'Kapatmak uygulamayı sistem tepsisine gizler. Bağlantıyı kes, yönlendirmeyi durdurur.' 50 12
$null=Label $settingsPage 'Make it yours' 'Size göre ayarlayın' 40 27
$settingsNotice=Label $settingsPage '' '' 75
$appearance=Card $settingsPage
$null=Label $appearance 'Appearance' 'Görünüm' 32 17
$themeRow=Row $appearance;$systemTheme=Button $themeRow 'System' 'Sistem';$lightTheme=Button $themeRow 'Light' 'Açık';$darkTheme=Button $themeRow 'Dark' 'Koyu'
$minimize=Check $appearance 'Close to tray' 'Kapatınca sistem tepsisine gizle' ([bool]$script:settings.minimizeToTray)
$advancedToggle=Check $settingsPage 'Advanced connection settings' 'Gelişmiş bağlantı ayarları' $false
$advancedPanel=[Windows.Controls.StackPanel]::new();$advancedPanel.Visibility='Collapsed';$settingsPage.Children.Add($advancedPanel)|Out-Null
$null=Label $advancedPanel 'Phone IPv4 address • shown by the phone' 'Telefon IPv4 adresi • telefonda gösterilir' 30 12
$address=TextField $advancedPanel $script:settings.phoneAddress
$null=Label $advancedPanel 'Proxy port • normally 1080' 'Proxy bağlantı noktası • genellikle 1080' 30 12
$port=TextField $advancedPanel ([string]$script:settings.port)
$null=Label $advancedPanel 'Windows Wi-Fi adapter • Auto detects the active hotspot adapter' 'Windows Wi-Fi bağdaştırıcısı • Otomatik etkin bağdaştırıcıyı algılar' 30 12
$adapter=[Windows.Controls.ComboBox]::new();$adapter.IsEditable=$true;$advancedPanel.Children.Add($adapter)|Out-Null
function Refresh-AdapterChoices {
    $current=$adapter.Text
    $adapter.Items.Clear()
    $adapter.Items.Add('Auto')|Out-Null
    $seen=@{'Auto'=$true}
    try {
        $wlanGuids=@{}
        foreach($w in @([SplitWireNative.ClientIdentity]::GetWifiInterfaces())){$wlanGuids[$w.InterfaceGuid]=$true}
        foreach($nic in @(Get-NetAdapter -ErrorAction SilentlyContinue)){
            $isWifi=$false
            try{$isWifi=$wlanGuids.ContainsKey([Guid]::Parse($nic.InterfaceGuid))}catch{}
            if($isWifi -or $nic.Name -match 'Wi-Fi|WLAN|Kablosuz' -or $nic.InterfaceDescription -match 'Wi-Fi|Wireless|WLAN'){
                if(-not $seen.ContainsKey($nic.Name)){$adapter.Items.Add($nic.Name)|Out-Null;$seen[$nic.Name]=$true}
            }
        }
    } catch { }
    if(-not [string]::IsNullOrWhiteSpace($current) -and -not $seen.ContainsKey($current)){$adapter.Items.Add($current)|Out-Null}
    $adapter.Text=if([string]::IsNullOrWhiteSpace($current)){[string]$script:settings.interfaceAlias}else{$current}
}
$adapter.Text=[string]$script:settings.interfaceAlias
Refresh-AdapterChoices
$null=Label $advancedPanel 'DNS server • encrypted DoH runs through the phone' 'DNS sunucusu • şifreli DoH telefon üzerinden çalışır' 30 12
$dnsKeys=@('cloudflare','google','quad9','adguard','udp','custom')
$dnsBox=[Windows.Controls.ComboBox]::new();$advancedPanel.Children.Add($dnsBox)|Out-Null
function Refresh-DnsLabels {
    $selectedIndex=$dnsBox.SelectedIndex
    if($selectedIndex -lt 0){$selectedIndex=[Array]::IndexOf($dnsKeys,[string]$script:settings.dnsPreset)}
    if($selectedIndex -lt 0){$selectedIndex=0}
    $dnsBox.Items.Clear()
    $labels=@(
        (T 'Cloudflare DoH (1.1.1.1)' 'Cloudflare DoH (1.1.1.1)'),
        (T 'Google DoH (8.8.8.8)' 'Google DoH (8.8.8.8)'),
        (T 'Quad9 DoH (9.9.9.9)' 'Quad9 DoH (9.9.9.9)'),
        (T 'AdGuard DoH (94.140.14.14)' 'AdGuard DoH (94.140.14.14)'),
        (T 'Plain UDP DNS (1.1.1.1:53)' 'Düz UDP DNS (1.1.1.1:53)'),
        (T 'Custom DoH (HTTPS URL)' 'Özel DoH (HTTPS adresi)')
    )
    foreach($item in $labels){$dnsBox.Items.Add($item)|Out-Null}
    $dnsBox.SelectedIndex=$selectedIndex
}
$customDohLabel=Label $advancedPanel 'Custom DoH URL • https://...' 'Özel DoH adresi • https://...' 28 12
$customDoh=TextField $advancedPanel ([string]$script:settings.customDohUrl)
function Update-CustomDohVisibility {
    $isCustom=($dnsBox.SelectedIndex -ge 0 -and $dnsKeys[$dnsBox.SelectedIndex] -eq 'custom')
    $vis=if($isCustom){'Visible'}else{'Collapsed'}
    $customDohLabel.Visibility=$vis;$customDoh.Visibility=$vis
}
$dnsBox.Add_SelectionChanged({Update-CustomDohVisibility})
Refresh-DnsLabels
Update-CustomDohVisibility
$null=Label $advancedPanel 'TUN MTU • 1280 to 1500 (1400 recommended for cellular UDP)' 'TUN MTU • 1280 ile 1500 arası (mobil UDP için 1400 önerilir)' 30 12
$mtuField=TextField $advancedPanel ([string]$script:settings.mtu)
$dataSaver=Check $advancedPanel 'Data saver • pause Windows Update & OneDrive while tethered' 'Veri tasarrufu • bağlıyken Windows Update ve OneDrive''ı duraklat' ([bool]$script:settings.dataSaver)
$bypassLan=Check $advancedPanel 'Bypass local LAN (192.168.x.x / 10.x.x.x)' 'Yerel ağı (LAN) atla (192.168.x.x / 10.x.x.x)' ([bool]$script:settings.bypassLan)
$blockQuic=Check $advancedPanel 'Block QUIC (UDP 443) • forces browsers to TCP for DPI bypass' 'QUIC (UDP 443) engelle • tarayıcıları DPI aşma için TCP''ye yönlendirir' ([bool]$script:settings.blockQuic)
$null=Label $advancedPanel 'Bypassed apps (split tunnel) • comma-separated .exe names, e.g. steam.exe' 'Tünel dışı uygulamalar (bölünmüş tünel) • virgülle ayrılmış .exe adları, örn. steam.exe' 30 12
$bypassAppsField=TextField $advancedPanel ([string]$script:settings.bypassApps)
$null=Label $advancedPanel 'ADB executable path (USB mode) • leave blank to auto-detect' 'ADB yürütülebilir yolu (USB modu) • otomatik algılama için boş bırakın' 30 12
$adbPathField=TextField $advancedPanel ([string]$script:settings.adbPath)
$ipv6=Check $advancedPanel 'IPv6 destinations • experimental' 'IPv6 hedefleri • deneysel' ([bool]$script:settings.ipv6)
$null=Label $advancedPanel 'Requires working cellular IPv6. IPv4 is the tested default. This setting does not disable IPv6 elsewhere in Windows.' 'Çalışan mobil IPv6 gerekir. Test edilmiş varsayılan IPv4''tür. Bu ayar Windows''un diğer bağlantılarında IPv6''yı kapatmaz.' 70 12
$paste=Button $advancedPanel 'Paste phone setup' 'Telefon kurulumunu yapıştır'
$saveRow=Row $advancedPanel;$save=Button $saveRow 'Save for next connection' 'Sonraki bağlantı için kaydet';$discard=Button $saveRow 'Discard edits' 'Düzenlemeleri iptal et'
$null=Label $settingsPage 'Language and theme apply immediately. Draft edits stay intact.' 'Dil ve tema hemen uygulanır. Taslak değişiklikler korunur.' 60 12
$null=Label $help 'A few steps to get online' 'Bağlanmak için birkaç adım' 40 27
$null=Label $help '1. Stop PdaNet sharing. Enable mobile data and Wi-Fi.\n2. Start sharing in AkisLink on the phone.\n3. Join the displayed Wi-Fi network on this PC.\n4. Click Connect and allow the Windows administrator prompt.\n5. Check internet, then try your apps.' '1. PdaNet paylaşımını durdurun. Mobil veriyi ve Wi-Fi''ı açın.\n2. Telefonda AkisLink paylaşımını başlatın.\n3. PC''den gösterilen Wi-Fi ağına katılın.\n4. Bağlan''a tıklayıp Windows yönetici isteğine izin verin.\n5. İnterneti kontrol edip uygulamalarınızı deneyin.' 170
$guideCard=Card $help
$null=Label $guideCard 'What AkisLink does' 'AkisLink ne yapar' 32 17
$null=Label $guideCard 'Windows creates a temporary network adapter. The phone forwards TCP and UDP through mobile data, without a remote VPN server. DNS over HTTPS runs through the phone with certificate verification. DPI bypass is optional and selected on the phone.' 'Windows geçici bir ağ bağdaştırıcısı oluşturur. Telefon, TCP ve UDP''yi uzak VPN sunucusu olmadan mobil veriden iletir. Sertifika doğrulamalı HTTPS üzerinden DNS, telefondan çalışır. DPI engel aşma isteğe bağlıdır ve telefondan seçilir.' 110
$null=Label $help 'Before joining GSBWIFI or eduroam, disconnect AkisLink. Captive login and EAP authentication require separate diagnosis. Keep eduroam certificate checks enabled.' 'GSBWIFI veya eduroam''a katılmadan önce AkisLink bağlantısını kesin. Giriş sayfası ve EAP kimlik doğrulaması ayrı tanılama gerektirir. eduroam sertifika kontrollerini açık tutun.' 90
$null=Label $help 'Preview limitations: carrier sharing accounting, sustained stability and game/voice performance are unverified. A successful internet check does not confirm carrier billing or every app. USB Cable mode uses UDP-over-TCP over ADB for full TCP + UDP sharing while charging.' 'Ön sürüm sınırlamaları: operatör paylaşım kotası, uzun süreli kararlılık ve oyun/ses performansı doğrulanmadı. Başarılı internet kontrolü operatör kotasını veya tüm uygulamaları doğrulamaz. USB Kablo modu şarj ederken tam TCP + UDP paylaşımı için ADB üzerinden UDP-over-TCP kullanır.' 100 12
$null=Label $diagnosticPage 'Understand what happened' 'Ne olduğunu anlayın' 40 27
$diagnostics=TextField $diagnosticPage '';$diagnostics.IsReadOnly=$true;$diagnostics.AcceptsReturn=$true;$diagnostics.VerticalScrollBarVisibility='Auto';$diagnostics.Height=250;$diagnostics.FontFamily='Consolas';$diagnostics.FontSize=13
$diagRow=Row $diagnosticPage
$report=Button $diagRow 'Copy private-safe report' 'Gizli bilgiler çıkarılmış raporu kopyala'
$copyProxy=Button $diagRow 'Copy SOCKS5 proxy' 'SOCKS5 proxy kopyala'
$logs=Button $diagRow 'Open technical log' 'Teknik günlüğü aç'
$null=Label $diagnosticPage 'Reports exclude passwords, browsing history and Wi-Fi names. Nothing is uploaded automatically. Raw logs may contain addresses and English engine messages. Internet check sends one small HTTPS request to Google''s connectivity endpoint.' 'Raporlar parolaları, gezinme geçmişini ve Wi-Fi adlarını içermez. Hiçbir şey otomatik yüklenmez. Ham günlükler adresler ve İngilizce motor iletileri içerebilir. İnternet kontrolü Google''ın bağlantı uç noktasına küçük bir HTTPS isteği gönderir.' 110 12
function Apply-Theme {
    $dark=$script:settings.theme -eq 'dark'
    if($script:settings.theme -eq 'system'){try{$dark=(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -Name AppsUseLightTheme -ErrorAction Stop).AppsUseLightTheme -eq 0}catch{$dark=$false}}
    $colors=if($dark){@{Canvas='#101722';Surface='#192333';Field='#111C2C';Ink='#EDF4FF';Muted='#ABC0D8';Line='#2A3B50'}}else{@{Canvas='#F4F7FB';Surface='#FFFFFF';Field='#EEF3FA';Ink='#152942';Muted='#556B83';Line='#D7E2EE'}}
    foreach($key in $colors.Keys){$form.Resources[$key]=[Windows.Media.BrushConverter]::new().ConvertFromString($colors[$key]);if($script:popup){$script:popup.Resources[$key]=$form.Resources[$key]}}
    Show-Page $script:pageIndex
}
function Refresh-UI {
    foreach($translation in $script:translations){$translation[0].($translation[3])=T $translation[1] $translation[2]}
    $langEn.IsEnabled=$script:settings.language -ne 'en';$langTr.IsEnabled=$script:settings.language -ne 'tr'
    $form.FindName('Tagline').Text=T 'Mobile internet, made simple' 'Mobil internet, kolayca'
    Refresh-DnsLabels
    Apply-Theme;Update-State
}
function Guard([scriptblock]$operation){try{& $operation}catch{$validation.Text=(T 'Could not complete that action. Details: ' 'İşlem tamamlanamadı. Ayrıntı: ')+$_.Exception.Message}}
function On-Click($control,[scriptblock]$operation){$handler={Guard $operation}.GetNewClosure();$control.Add_Click($handler)}
$script:worker=$null;$script:pending=$false;$script:active=$false;$script:lastError='';$script:healthCode='UNKNOWN';$script:healthJob=$null;$script:healthGeneration='';$script:healthAt='';$script:sessionFingerprint=''
$script:exitRequested=$false;$script:healthReason='';$script:lastSession='';$script:lastDiagnostics=''
$script:apiPort=0;$script:apiSecret='';$script:sessionStartedUtc=$null;$script:prevDl=0L;$script:prevUl=0L;$script:prevPollUtc=$null
function Fingerprint($s){
    $mode=if($s.connectionMode){[string]$s.connectionMode}else{'wifi'}
    $adb=if($s.adbPath){[string]$s.adbPath}else{''}
    $dns=if($s.dnsPreset){$s.dnsPreset}else{'cloudflare'}
    $doh=if($s.customDohUrl){$s.customDohUrl}else{''}
    $m=if($s.mtu){[int]$s.mtu}else{1400}
    $lan=if($null -ne $s.bypassLan){[bool]$s.bypassLan}else{$true}
    $quic=if($null -ne $s.blockQuic){[bool]$s.blockQuic}else{$false}
    $saver=if($null -ne $s.dataSaver){[bool]$s.dataSaver}else{$false}
    $apps=if($s.bypassApps){[string]$s.bypassApps}else{''}
    @($mode,$adb,$s.ssid,$s.phoneAddress,$s.port,$s.interfaceAlias,$s.ipv6,$dns,$doh,$m,$lan,$quic,$saver,$apps) -join '|'
}
function Applied-Session {
    $path=Join-Path $runtime 'applied-settings.json'
    if(Test-Path -LiteralPath $path){try {return (Get-Content -LiteralPath $path -Raw -Encoding UTF8|ConvertFrom-Json)}catch{}}
    return $null
}
function Recovery-Message([string]$code) {
    switch($code) {
        'CLIENT_ALREADY_RUNNING' {T 'Another AkisLink or older desktop client is running. Disconnect it before starting this version.' 'Başka bir AkisLink veya eski masaüstü istemcisi çalışıyor. Bu sürümü başlatmadan önce onun bağlantısını kesin.'}
        'WIFI_TIMEOUT' {T 'Phone Wi-Fi was not joined. Start the phone hotspot and open Windows Wi-Fi, then retry.' 'Telefon Wi-Fi ağına katılınmadı. Telefon erişim noktasını başlatın, Windows Wi-Fi ekranını açıp tekrar deneyin.'}
        'ADB_MISSING' {T 'adb.exe was not found for USB mode. Install Android platform-tools or set the ADB path in Settings → Advanced.' 'USB modu için adb.exe bulunamadı. Android platform-tools kurun veya Ayarlar → Gelişmiş bölümünden ADB yolunu seçin.'}
        'USB_NO_DEVICE' {T 'No authorized USB Android phone was found. Plug in the cable, enable USB debugging, accept the phone prompt, and retry.' 'Yetkili USB Android telefonu bulunamadı. Kabloyu takın, USB hata ayıklamayı açın, telefondaki izni onaylayıp tekrar deneyin.'}
        'PHONE_UNREACHABLE' {T 'The phone forwarder is unreachable. Start sharing on the phone; check its address and port in Settings.' 'Telefon ileticisine ulaşılamıyor. Telefonda paylaşımı başlatın; Ayarlardan adresini ve bağlantı noktasını kontrol edin.'}
        'PHONE_NOT_READY' {T 'The phone answered but forwarding is not ready. Restart phone sharing and retry.' 'Telefon yanıt verdi ancak iletim hazır değil. Telefon paylaşımını yeniden başlatıp tekrar deneyin.'}
        'SSID_INVALID' {T 'Enter the Wi-Fi name shown by the phone, up to 32 bytes.' 'Telefonda gösterilen Wi-Fi adını girin; en fazla 32 bayt.'}
        'START_DENIED' {T 'Administrator permission was not granted or the helper could not start. Click Connect and allow the Windows prompt.' 'Yönetici izni verilmedi veya yardımcı başlatılamadı. Bağlan seçeneğini kullanıp Windows isteğine izin verin.'}
        'ENGINE_EXIT' {T 'The routing engine stopped unexpectedly. Retry; inspect the technical log if it repeats.' 'Yönlendirme motoru beklenmedik şekilde durdu. Tekrar deneyin; tekrarlanırsa teknik günlüğü inceleyin.'}
        default {T 'Connection stopped. Check the phone hotspot, mobile data and administrator permission, then retry.' 'Bağlantı durdu. Telefon erişim noktasını, mobil veriyi ve yönetici iznini kontrol edip tekrar deneyin.'}
    }
}
function Update-Telemetry([bool]$isActive) {
    if(-not $isActive){
        $telemetry.Visibility='Collapsed'
        $script:apiPort=0;$script:apiSecret='';$script:sessionStartedUtc=$null;$script:prevDl=0L;$script:prevUl=0L;$script:prevPollUtc=$null
        return ''
    }
    if($script:apiPort -le 0){
        $apiPath=Join-Path $runtime 'api-session.json'
        if(Test-Path -LiteralPath $apiPath){
            try{
                $apiInfo=Get-Content -LiteralPath $apiPath -Raw -Encoding UTF8|ConvertFrom-Json
                $script:apiPort=[int]$apiInfo.port;$script:apiSecret=[string]$apiInfo.secret
                if($apiInfo.startedUtc){$script:sessionStartedUtc=[DateTime]::Parse($apiInfo.startedUtc).ToUniversalTime()}
            }catch{}
        }
    }
    $snap=[SplitWireNative.ClientIdentity]::FetchTelemetry($script:apiPort,$script:apiSecret)
    if(-not $snap.Available){
        $telemetry.Visibility='Collapsed'
        return ''
    }
    $now=[DateTime]::UtcNow
    $dlRate=0L;$ulRate=0L
    if($script:prevPollUtc){
        $dt=($now - $script:prevPollUtc).TotalSeconds
        if($dt -ge 0.2){
            $dlRate=[long][Math]::Max(0,($snap.DownloadTotal - $script:prevDl)/$dt)
            $ulRate=[long][Math]::Max(0,($snap.UploadTotal - $script:prevUl)/$dt)
        }
    }
    $script:prevDl=$snap.DownloadTotal;$script:prevUl=$snap.UploadTotal;$script:prevPollUtc=$now
    $uptimeText=''
    if($script:sessionStartedUtc){
        $span=$now - $script:sessionStartedUtc
        if($span.TotalSeconds -ge 0){$uptimeText=' • '+$span.ToString('hh\:mm\:ss')}
    }
    $totalText=Format-ByteSize ($snap.DownloadTotal + $snap.UploadTotal)
    $telemetry.Text=(T "↓ $(Format-ByteSize $dlRate)/s • ↑ $(Format-ByteSize $ulRate)/s • Session: $totalText • Active: $($snap.ActiveConnections)$uptimeText" "↓ $(Format-ByteSize $dlRate)/s • ↑ $(Format-ByteSize $ulRate)/s • Oturum: $totalText • Aktif: $($snap.ActiveConnections)$uptimeText")
    $telemetry.Visibility='Visible'
    return $totalText
}
function Update-State {
    $active=$false;$ownedPid=0;$pidPath=Join-Path $runtime 'client.pid'
    if(Test-Path -LiteralPath $pidPath){
        if([int]::TryParse((Get-Content -LiteralPath $pidPath -Raw).Trim(),[ref]$ownedPid)){
            $process=Get-Process -Id $ownedPid -ErrorAction SilentlyContinue
            if($process -and $process.ProcessName -eq 'sing-box'){
                $active=[string]::Equals([SplitWireNative.ClientIdentity]::GetPath($ownedPid),[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'bin/sing-box.exe')),[StringComparison]::OrdinalIgnoreCase)
            }
        }
    }
    if($SmokeTest -and $script:forcedState){$active=$script:forcedState -eq 'ACTIVE';$script:pending=$script:forcedState -eq 'PENDING'}
    $script:active=$active
    $statePath=Join-Path $runtime 'session-state.json';$stateCode=''
    if(Test-Path -LiteralPath $statePath){try{$state=Get-Content -LiteralPath $statePath -Raw -Encoding UTF8|ConvertFrom-Json;$stateCode=[string]$state.code;if(-not $active -and $state.phase -eq 'FAILED'){$script:lastError=$stateCode}}catch{}}
    $generation=if($active){[string]$ownedPid}else{''}
    if($script:lastSession -ne $generation){$script:healthCode='UNKNOWN';$script:healthAt='';$script:lastSession=$generation;$script:apiPort=0}
    if($active){
        $status.Text=T 'Routing ready • internet check needed' 'Yönlendirme hazır • internet kontrolü gerekli';$status.Foreground=[Windows.Media.Brushes]::SteelBlue
        if($script:healthCode -eq 'PASS'){$status.Text=T 'Internet check passed' 'İnternet kontrolü başarılı';$status.Foreground=[Windows.Media.Brushes]::ForestGreen}
        $hint.Text=T 'The forwarding engine is running. Use Check internet to verify; test individual apps separately.' 'İletim motoru çalışıyor. Doğrulamak için İnterneti kontrol et''i kullanın; uygulamaları ayrıca test edin.'
        $script:pending=$false
    } elseif($script:pending){
        $status.Text=T 'Waiting for phone' 'Telefon bekleniyor';$status.Foreground=[Windows.Media.Brushes]::DarkOrange
        $hint.Text=if($script:settings.connectionMode -eq 'usb'){T 'Plug in your phone over USB and start USB Cable sharing in AkisLink on the phone. Cancel stops waiting.' 'Telefonu USB ile bağlayın ve telefondaki AkisLink''te USB Kablo paylaşımını başlatın. İptal et, beklemeyi durdurur.'}else{T 'Join the selected hotspot in Windows Wi-Fi. Cancel stops waiting.' 'Windows Wi-Fi''dan seçili erişim noktasına katılın. İptal et, beklemeyi durdurur.'}
        if($script:worker){$script:worker.Refresh();if($script:worker.HasExited){$script:pending=$false;if($stateCode){$script:lastError=$stateCode}else{$script:lastError='WORKER_STOPPED'}}}
    } else {
        $status.Text=T 'Disconnected' 'Bağlantı kesildi';$status.Foreground=[Windows.Media.Brushes]::Gray
        $hint.Text=if($script:settings.connectionMode -eq 'usb'){T 'Switch your phone AkisLink app to USB Cable, start sharing, plug in USB, and click Connect.' 'Telefonunuzdaki AkisLink''i USB Kablo moduna alın, paylaşımı başlatın, USB''yi takıp Bağlan''a tıklayın.'}else{T 'Start sharing on the phone, join its Wi-Fi network and click Connect.' 'Telefonda paylaşımı başlatın, Wi-Fi ağına katılın ve Bağlan''a tıklayın.'}
        if($script:lastError){$hint.Text=Recovery-Message $script:lastError}
    }
    $isUsbMode=$script:settings.connectionMode -eq 'usb'
    $wifiFieldsPanel.Visibility=if($isUsbMode){'Collapsed'}else{'Visible'}
    $usbNotice.Visibility=if($isUsbMode){'Visible'}else{'Collapsed'}
    $wifi.Visibility=if($isUsbMode){'Collapsed'}else{'Visible'}
    $detectWifi.Visibility=if($isUsbMode){'Collapsed'}else{'Visible'}
    $accentBrush=[Windows.Media.BrushConverter]::new().ConvertFromString('#31BDE6')
    $wifiModeBtn.BorderBrush=if(-not $isUsbMode){$accentBrush}else{$form.Resources['Line']}
    $usbModeBtn.BorderBrush=if($isUsbMode){$accentBrush}else{$form.Resources['Line']}
    $wifiModeBtn.IsEnabled=-not($active -or $script:pending)
    $usbModeBtn.IsEnabled=-not($active -or $script:pending)
    $sessionTotal=if($SmokeTest){''}else{Update-Telemetry $active}
    $savedPending=$false;$applied=Applied-Session
    if($active -and $applied){$savedPending=(Fingerprint $applied) -ne (Fingerprint $script:settings)}
    $settingsNotice.Text=if($savedPending){T 'Saved changes are pending. Disconnect and reconnect to apply them; the running session keeps its previous settings.' 'Kaydedilen değişiklikler bekliyor. Uygulamak için bağlantıyı kesip yeniden bağlanın; çalışan oturum önceki ayarlarını korur.'}else{T 'Save stages changes for the next connection. While connecting, settings are locked. Running routing is never restarted by saving.' 'Kaydet, değişiklikleri sonraki bağlantı için hazırlar. Bağlanırken ayarlar kilitlenir. Kaydetmek çalışan yönlendirmeyi yeniden başlatmaz.'}
    $action.Content=if($active){T 'Disconnect' 'Bağlantıyı kes'}elseif($script:pending){T 'Cancel connection' 'Bağlantıyı iptal et'}else{T 'Connect' 'Bağlan'};if($script:popupAction){$script:popupAction.Content=$action.Content}
    $network.IsEnabled=-not($active -or $script:pending)
    $detectWifi.IsEnabled=-not($active -or $script:pending)
    foreach($field in @($address,$port,$adapter,$dnsBox,$customDoh,$mtuField,$dataSaver,$bypassLan,$blockQuic,$bypassAppsField,$adbPathField,$ipv6,$paste,$save,$discard)){$field.IsEnabled=-not $script:pending}
    $check.IsEnabled=$active -and -not $script:healthJob
    $health.Text=switch($script:healthCode){
        'PASS' {T "HTTPS check passed at $($script:healthAt). This verifies one endpoint, not every application." "HTTPS kontrolü $($script:healthAt) saatinde başarılı oldu. Bu, her uygulamayı değil, tek uç noktayı doğrular."}
        'FAIL' {T 'Internet check failed. Confirm mobile data; try the phone Default + DPI Bypass preset, then retry. Technical details are in Diagnostics.' 'İnternet kontrolü başarısız. Mobil veriyi doğrulayın; telefonda Varsayılan + DPI engel aşma ön ayarını deneyip tekrar kontrol edin. Teknik ayrıntılar Tanılama''da.'}
        'CHECKING' {T 'Checking HTTPS over the current route…' 'Mevcut yönlendirmeden HTTPS kontrol ediliyor…'}
        default {T 'Internet has not been checked for this routing session.' 'Bu yönlendirme oturumunda internet kontrol edilmedi.'}
    }
    $diagText="AkisLink $(Get-SplitWireVersion)`r`n"+
        (T 'Mode: ' 'Mod: ')+$script:settings.connectionMode+"`r`n"+
        (T 'Engine running: ' 'Motor çalışıyor: ')+$active+"`r`n"+
        (T 'DNS preset: ' 'DNS ön ayarı: ')+$script:settings.dnsPreset+" (MTU=$($script:settings.mtu), DataSaver=$($script:settings.dataSaver), LAN bypass=$($script:settings.bypassLan), Block QUIC=$($script:settings.blockQuic))`r`n"+
        (T 'Bypassed apps: ' 'Tünel dışı uygulamalar: ')+$(if($script:settings.bypassApps){$script:settings.bypassApps}else{'none'})+"`r`n"+
        (T 'Internet check: ' 'İnternet kontrolü: ')+$script:healthCode+"`r`n"+
        (T 'Last error code: ' 'Son hata kodu: ')+$script:lastError+" $stateCode`r`n"+
        (T 'Pending saved settings: ' 'Bekleyen kayıtlı ayarlar: ')+$savedPending+"`r`n"+
        (T 'Carrier accounting: unverified' 'Operatör kota hesaplaması: doğrulanmadı')+"`r`n"+$script:healthReason
    if($script:loadWarning){$diagText+="`r`nSETTINGS_LOAD: "+(T 'Saved settings could not be read. Defaults loaded; saving will replace the file.' 'Kayıtlı ayarlar okunamadı. Varsayılanlar yüklendi; kaydetmek dosyayı değiştirecek.')}
    if($diagText -ne $script:lastDiagnostics){
        $diagnostics.Text=$diagText
        $script:lastDiagnostics=$diagText
    }
    $trayStatus=if($active){if($sessionTotal){(T 'Routing ready' 'Yönlendirme hazır')+" ($sessionTotal)"}else{T 'Routing ready' 'Yönlendirme hazır'}}else{T 'Disconnected' 'Bağlantı kesildi'}
    $tray.Text=('AkisLink - '+$trayStatus).Substring(0,[Math]::Min(63,('AkisLink - '+$trayStatus).Length))
}
On-Click $langEn {$script:settings.language='en';$validation.Text='';Save-Settings;Refresh-UI}
On-Click $langTr {$script:settings.language='tr';$validation.Text='';Save-Settings;Refresh-UI}
On-Click $wifiModeBtn {$script:settings.connectionMode='wifi';$script:lastError='';$validation.Text='';Save-Settings;Update-State}
On-Click $usbModeBtn {$script:settings.connectionMode='usb';$script:lastError='';$validation.Text='';Save-Settings;Update-State}
On-Click $wifi {Start-Process explorer.exe 'ms-availablenetworks:'}
On-Click $detectWifi {
    $wlanList=@([SplitWireNative.ClientIdentity]::GetWifiInterfaces())
    $hotspot=$wlanList | Where-Object { $_.IsConnected -and $_.Ssid -match '^DIRECT-(AL|SW)-' } | Select-Object -First 1
    if($hotspot){
        $network.Text=$hotspot.Ssid
        $validation.Text=(T 'Detected phone hotspot: ' 'Algılanan telefon erişim noktası: ')+$hotspot.Ssid
    } else {
        $validation.Text=T 'No DIRECT-AL-* phone hotspot is currently connected. Join it in Windows Wi-Fi first.' 'Şu anda bağlı DIRECT-AL-* telefon erişim noktası yok. Önce Windows Wi-Fi''dan bağlanın.'
    }
}
$advancedToggle.Add_Checked({$advancedPanel.Visibility='Visible';Refresh-AdapterChoices});$advancedToggle.Add_Unchecked({$advancedPanel.Visibility='Collapsed'})
$minimize.Add_Checked({Guard {$script:settings.minimizeToTray=$true;Save-Settings}});$minimize.Add_Unchecked({Guard {$script:settings.minimizeToTray=$false;Save-Settings}})
On-Click $systemTheme {$script:settings.theme='system';Save-Settings;Apply-Theme;Update-State}
On-Click $lightTheme {$script:settings.theme='light';Save-Settings;Apply-Theme;Update-State}
On-Click $darkTheme {$script:settings.theme='dark';Save-Settings;Apply-Theme;Update-State}
function Stop-Connection {
    $script:pending=$false;$script:healthCode='UNKNOWN'
    & (Join-Path $PSScriptRoot 'Stop-Hotspot.ps1') | Out-Null
    $script:lastError='';Update-State
}
function Start-Connection {
    try {
        if($script:settings.connectionMode -ne 'usb'){
            $ssid=$network.Text.Trim();if([string]::IsNullOrWhiteSpace($ssid) -or [Text.Encoding]::UTF8.GetByteCount($ssid) -gt 32 -or $ssid -match '[\x00-\x1f]'){throw 'SSID_INVALID'}
            $script:settings.ssid=$ssid
        }
        Save-Settings;$script:lastError=''
        $path=Join-Path $PSScriptRoot 'ClientWorker.ps1'
        $script:worker=Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -PassThru -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+$path+'"'),'-SettingsPath',('"'+$settingsPath+'"'))
        $script:pending=$true;Update-State
    } catch {$script:lastError=if($_.Exception.Message -eq 'SSID_INVALID'){'SSID_INVALID'}else{'START_DENIED'};$validation.Text=T 'Check the phone connection mode and allow the administrator prompt.' 'Telefon bağlantı modunu kontrol edin ve yönetici isteğine izin verin.';Update-State}
}
On-Click $save {
    $parsed=$null
    if(-not [Net.IPAddress]::TryParse($address.Text.Trim(),[ref]$parsed) -or $parsed.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork){$validation.Text=T 'Enter a valid phone IPv4 address, usually 192.168.49.1.' 'Geçerli bir telefon IPv4 adresi girin; genellikle 192.168.49.1.';$address.Focus()|Out-Null;return}
    $adapterVal=$adapter.Text.Trim()
    if([string]::IsNullOrWhiteSpace($adapterVal)){$adapterVal='Auto';$adapter.Text='Auto'}
    if(-not $script:active){
        if([string]::IsNullOrWhiteSpace($network.Text) -or [Text.Encoding]::UTF8.GetByteCount($network.Text.Trim()) -gt 32 -or $network.Text -match '[\x00-\x1f]'){$validation.Text=T 'Enter a valid phone Wi-Fi name.' 'Geçerli bir telefon Wi-Fi adı girin.';return}
    }
    $parsedPort=0;if(-not [int]::TryParse($port.Text,[ref]$parsedPort) -or $parsedPort -lt 1 -or $parsedPort -gt 65535){$validation.Text=T 'Port must be 1 to 65535.' 'Bağlantı noktası 1 ile 65535 arasında olmalı.';return}
    $parsedMtu=0;if(-not [int]::TryParse($mtuField.Text,[ref]$parsedMtu) -or $parsedMtu -lt 1280 -or $parsedMtu -gt 1500){$validation.Text=T 'MTU must be 1280 to 1500.' 'MTU 1280 ile 1500 arasında olmalı.';$mtuField.Focus()|Out-Null;return}
    $selectedDns=if($dnsBox.SelectedIndex -ge 0){$dnsKeys[$dnsBox.SelectedIndex]}else{'cloudflare'}
    $dohVal=$customDoh.Text.Trim()
    if($selectedDns -eq 'custom'){
        $dohUri=$null
        if(-not [Uri]::TryCreate($dohVal,[UriKind]::Absolute,[ref]$dohUri) -or $dohUri.Scheme -ne 'https' -or [string]::IsNullOrWhiteSpace($dohUri.Host)){
            $validation.Text=T 'Custom DoH URL must start with https:// and include a valid host.' 'Özel DoH adresi https:// ile başlamalı ve geçerli bir sunucu içermelidir.'
            $customDoh.Focus()|Out-Null;return
        }
    }
    $normalizedApps=''
    try { $normalizedApps = Validate-BypassApps $bypassAppsField.Text }
    catch {
        $validation.Text=T 'Enter valid process file names separated by commas (e.g. steam.exe), without folder paths.' 'Klasör yolu olmadan virgülle ayrılmış geçerli işlem dosya adları girin (örn. steam.exe).'
        $bypassAppsField.Focus()|Out-Null;return
    }
    $bypassAppsField.Text=$normalizedApps
    $script:settings.phoneAddress=$address.Text.Trim()
    $script:settings.port=$parsedPort
    $script:settings.interfaceAlias=$adapterVal
    $script:settings.dnsPreset=$selectedDns
    $script:settings.customDohUrl=$dohVal
    $script:settings.mtu=$parsedMtu
    $script:settings.dataSaver=[bool]$dataSaver.IsChecked
    $script:settings.bypassLan=[bool]$bypassLan.IsChecked
    $script:settings.blockQuic=[bool]$blockQuic.IsChecked
    $script:settings.bypassApps=$normalizedApps
    $script:settings.adbPath=$adbPathField.Text.Trim()
    $script:settings.ipv6=[bool]$ipv6.IsChecked
    if(-not $script:active){$script:settings.ssid=$network.Text.Trim()}
    Save-Settings;$validation.Text=T 'Saved. These values apply on the next connection.' 'Kaydedildi. Bu değerler sonraki bağlantıda uygulanır.';Update-State
}
On-Click $discard {
    $address.Text=$script:settings.phoneAddress
    $port.Text=[string][int]$script:settings.port
    $adapter.Text=$script:settings.interfaceAlias
    $dnsIdx=[Array]::IndexOf($dnsKeys,[string]$script:settings.dnsPreset)
    $dnsBox.SelectedIndex=if($dnsIdx -ge 0){$dnsIdx}else{0}
    $customDoh.Text=[string]$script:settings.customDohUrl
    Update-CustomDohVisibility
    $mtuField.Text=[string][int]$script:settings.mtu
    $dataSaver.IsChecked=[bool]$script:settings.dataSaver
    $bypassLan.IsChecked=[bool]$script:settings.bypassLan
    $blockQuic.IsChecked=[bool]$script:settings.blockQuic
    $bypassAppsField.Text=[string]$script:settings.bypassApps
    $adbPathField.Text=[string]$script:settings.adbPath
    $ipv6.IsChecked=[bool]$script:settings.ipv6
    $validation.Text=''
}
On-Click $paste {
    try {
        $data=[Windows.Forms.Clipboard]::GetText()|ConvertFrom-Json;$parsed=$null
        if(-not $data.ssid -or [Text.Encoding]::UTF8.GetByteCount([string]$data.ssid) -gt 32 -or [string]$data.ssid -match '[\x00-\x1f]' -or -not [Net.IPAddress]::TryParse([string]$data.phoneAddress,[ref]$parsed) -or $parsed.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or [int]$data.port -lt 1 -or [int]$data.port -gt 65535){throw 'SETUP_INVALID'}
        if($script:active -and $data.ssid -ne $script:settings.ssid){$validation.Text=T 'Disconnect before changing the phone Wi-Fi network.' 'Telefon Wi-Fi ağını değiştirmeden önce bağlantıyı kesin.';return}
        $network.Text=[string]$data.ssid;$address.Text=[string]$data.phoneAddress;$port.Text=[string][int]$data.port
        $validation.Text=T 'Setup pasted as a draft. Save before connecting.' 'Kurulum taslak olarak yapıştırıldı. Bağlanmadan önce kaydedin.'
    } catch {$validation.Text=T 'Use Copy PC setup in the phone app; clipboard data is invalid.' 'Telefon uygulamasında PC kurulumunu kopyala''yı kullanın; pano verisi geçersiz.'}
}
On-Click $check {
    $script:healthCode='CHECKING';$script:healthGeneration=$script:lastSession;$script:healthReason=''
    $script:healthJob=Start-Job -ScriptBlock {
        $result=& curl.exe --silent --show-error --output NUL --write-out '%{http_code}' --connect-timeout 4 --max-time 10 --noproxy '*' 'https://www.gstatic.com/generate_204' 2>$null
        [pscustomobject]@{passed=($LASTEXITCODE -eq 0 -and $result -eq '204');code=$LASTEXITCODE;http=[string]$result}
    };Update-State
}
On-Click $report {[Windows.Forms.Clipboard]::SetText($diagnostics.Text);$validation.Text=T 'Report copied. Nothing was uploaded.' 'Rapor kopyalandı. Hiçbir şey yüklenmedi.'}
On-Click $copyProxy {$proxyUri="socks5://$($script:settings.phoneAddress):$($script:settings.port)";[Windows.Forms.Clipboard]::SetText($proxyUri);$validation.Text=(T 'Copied SOCKS5 proxy for other devices: ' 'Diğer cihazlar için SOCKS5 proxy kopyalandı: ')+$proxyUri}
On-Click $logs {$path=Join-Path $runtime 'desktop-client.log';if(Test-Path -LiteralPath $path){Start-Process notepad.exe -ArgumentList ('"'+$path+'"')}}

On-Click $action {if($script:active -or $script:pending){Stop-Connection}else{Start-Connection}}
$form.FindName('Header').Add_MouseLeftButtonDown({param($sender,$event) if($event.OriginalSource -is [Windows.Controls.TextBlock] -or $event.OriginalSource -is [Windows.Controls.Border] -or $event.OriginalSource -is [Windows.Controls.Image]){Guard {$form.DragMove()}}})
On-Click ($form.FindName('MinimizeWindow')) {$form.WindowState='Minimized'}
On-Click ($form.FindName('CloseWindow')) {$form.Close()}
$tray=[Windows.Forms.NotifyIcon]::new();$tray.Icon=[Drawing.Icon]::new((Join-Path $PSScriptRoot 'assets/akislink.ico'));$tray.Visible=-not $SmokeTest
$script:popup=$null;$script:popupAction=$null
function Open-Window {if($script:popup){$script:popup.Hide()};$form.Show();$form.WindowState='Normal';$form.Activate()|Out-Null}
function New-TrayPopup {
    $script:popup=[Windows.Window]::new();$script:popup.Width=300;$script:popup.SizeToContent='Height';$script:popup.WindowStyle='None';$script:popup.AllowsTransparency=$true;$script:popup.Background=[Windows.Media.Brushes]::Transparent;$script:popup.ShowInTaskbar=$false;$script:popup.Topmost=$true;$script:popup.FontFamily='Segoe UI';$script:popup.FontSize=14;$script:popup.Resources=$form.Resources
    $border=[Windows.Controls.Border]::new();$border.SetResourceReference([Windows.Controls.Border]::BackgroundProperty,'Canvas');$border.SetResourceReference([Windows.Controls.Border]::BorderBrushProperty,'Line');$border.SetResourceReference([Windows.Documents.TextElement]::ForegroundProperty,'Ink');$border.BorderThickness=1;$border.CornerRadius=14;$border.Padding=18
    $panel=[Windows.Controls.StackPanel]::new();$border.Child=$panel;$script:popup.Content=$border
    $heading=Label $panel 'AkisLink' 'AkisLink' 30 21
    $open=Button $panel 'Open AkisLink' 'AkisLink''i aç';$open.HorizontalAlignment='Stretch';On-Click $open {Open-Window}
    $script:popupAction=Button $panel '' ''; $script:popupAction.HorizontalAlignment='Stretch';$script:popupAction.Background=[Windows.Media.BrushConverter]::new().ConvertFromString('#1277C7');$script:popupAction.Foreground=[Windows.Media.Brushes]::White
    On-Click $script:popupAction {$script:popup.Hide();if($script:active -or $script:pending){Stop-Connection}else{Open-Window;Start-Connection}}
    $exit=Button $panel 'Quit and stop routing' 'Çık ve yönlendirmeyi durdur';$exit.HorizontalAlignment='Stretch'
    On-Click $exit {if($script:active -or $script:pending){Stop-Connection};$script:exitRequested=$true;$form.Close()}
    $script:popup.Add_Deactivated({$script:popup.Hide()})
}
function Show-TrayPopup {
    if(-not $script:popup){New-TrayPopup};Refresh-UI
    $script:popup.Show();$script:popup.UpdateLayout()
    $source=[Windows.PresentationSource]::FromVisual($script:popup)
    $cursor=[Windows.Forms.Cursor]::Position;$screen=[Windows.Forms.Screen]::FromPoint($cursor).WorkingArea
    $point=$source.CompositionTarget.TransformFromDevice.Transform([Windows.Point]::new($cursor.X,$cursor.Y))
    $bottom=$source.CompositionTarget.TransformFromDevice.Transform([Windows.Point]::new($screen.Right,$screen.Bottom))
    $top=$source.CompositionTarget.TransformFromDevice.Transform([Windows.Point]::new($screen.Left,$screen.Top))
    $script:popup.Left=[Math]::Max($top.X,[Math]::Min($point.X-280,$bottom.X-310));$script:popup.Top=[Math]::Max($top.Y,[Math]::Min($point.Y-$script:popup.ActualHeight,$bottom.Y-$script:popup.ActualHeight-10))
    $script:popup.Activate()|Out-Null
}
$tray.Add_MouseUp({param($sender,$event) Guard {if($event.Button -eq [Windows.Forms.MouseButtons]::Right){Show-TrayPopup}else{Open-Window}}})
$form.Add_Closing({param($sender,$event)
    if($SmokeTest){return}
    if(-not $script:exitRequested -and $script:settings.minimizeToTray){$event.Cancel=$true;$form.Hide();return}
    try{if($script:active -or $script:pending){Stop-Connection}}catch{$event.Cancel=$true;$script:exitRequested=$false;$validation.Text=$_.Exception.Message}
})
$form.Add_PreviewKeyDown({param($sender,$event) if($event.Key -eq 'Escape'){if($script:popup){$script:popup.Hide()}}})
$timer=[Windows.Threading.DispatcherTimer]::new();$timer.Interval=[TimeSpan]::FromSeconds(1)
$showWindow=$null
if(-not $SmokeTest -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'release.json'))){$showWindow=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::AutoReset,'Local\AkisLinkShowWindow')}
$timer.Add_Tick({Guard {
    if($showWindow -and $showWindow.WaitOne(0)){Open-Window}
    if($script:healthJob -and $script:healthJob.State -in @('Completed','Failed','Stopped')){
        $result=Receive-Job $script:healthJob -ErrorAction SilentlyContinue;Remove-Job $script:healthJob -Force;$script:healthJob=$null
        if($script:healthGeneration -eq $script:lastSession -and $script:active){$script:healthCode=if($result.passed){'PASS'}else{'FAIL'};$script:healthAt=(Get-Date).ToString('HH:mm:ss');$script:healthReason="HTTPS204: curl=$($result.code), HTTP=$($result.http)"}else{$script:healthCode='UNKNOWN'}
    }
    Update-State
}})
$form.Add_Closed({$timer.Stop();$tray.Visible=$false;$tray.Dispose();if($script:popup){$script:popup.Close()};if($showWindow){$showWindow.Dispose()};if($script:healthJob){Stop-Job $script:healthJob;Remove-Job $script:healthJob -Force}})
$script:pageIndex=0;Refresh-UI
if($SmokeTest){
    $form.Show()
    function Pump {$frame=[Windows.Threading.DispatcherFrame]::new();$tick=[Windows.Threading.DispatcherTimer]::new();$tick.Interval=[TimeSpan]::FromMilliseconds(160);$tick.Add_Tick({$tick.Stop();$frame.Continue=$false}.GetNewClosure());$tick.Start();[Windows.Threading.Dispatcher]::PushFrame($frame)}
    function Click($button){$button.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))}
    function Snapshot($window,$name){$window.UpdateLayout();$bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new([int]$window.ActualWidth,[int]$window.ActualHeight,96,96,[Windows.Media.PixelFormats]::Pbgra32);$bitmap.Render($window);$encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new();$encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap));$file=[IO.File]::Create((Join-Path $runtime $name));try{$encoder.Save($file)}finally{$file.Dispose()}}
    $null=[SplitWireNative.ClientIdentity]::GetWifiInterfaces()
    $closedTel=[SplitWireNative.ClientIdentity]::FetchTelemetry(0,'')
    if($closedTel.Available){throw 'FetchTelemetry should return Available=false on port 0.'}
    if((Format-ByteSize 1048576) -notmatch '1[.,]0 MB'){throw 'Format-ByteSize MB formatting failed.'}
    $script:forcedState='IDLE';Save-Settings
    foreach($language in @('tr','en','tr','en')){
        if($language -eq 'tr'){Click $langTr}else{Click $langEn}
        $stored=Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8|ConvertFrom-Json
        if($stored.language -ne $language -or $validation.Text){throw ('Language save failed: '+$validation.Text)}
    }
    $address.Text='192.168.49.9';Click $langTr;if($address.Text -ne '192.168.49.9'){throw 'Language switch discarded draft.'}
    Show-Page 1;$advancedToggle.IsChecked=$true;$address.Text='invalid';Click $save;if(-not $validation.Text){throw 'IPv4 validation missing.'};Click $discard
    $port.Text='abc';Click $save;if(-not $validation.Text){throw 'Port validation missing.'};Click $discard
    $mtuField.Text='999';Click $save;if(-not $validation.Text){throw 'MTU validation missing.'};Click $discard
    $bypassAppsField.Text='..\bad.exe';Click $save;if(-not $validation.Text){throw 'BypassApps path validation missing.'};Click $discard
    $dnsBox.SelectedIndex=5;$customDoh.Text='http://insecure.example/dns-query';Click $save;if(-not $validation.Text){throw 'Custom DoH HTTPS validation missing.'}
    $customDoh.Text='https://dns.google/dns-query';$mtuField.Text='1360';$dataSaver.IsChecked=$true;$bypassLan.IsChecked=$true;$blockQuic.IsChecked=$true;$bypassAppsField.Text='steam, OneDrive.exe';Click $save
    $storedAdv=Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8|ConvertFrom-Json
    if($storedAdv.dnsPreset -ne 'custom' -or $storedAdv.mtu -ne 1360 -or -not $storedAdv.blockQuic -or -not $storedAdv.bypassLan -or -not $storedAdv.dataSaver -or $storedAdv.bypassApps -ne 'steam.exe, OneDrive.exe'){throw 'Advanced DNS/MTU/DataSaver/BypassApps settings did not persist.'}
    $dnsBox.SelectedIndex=0;$customDoh.Text='';$mtuField.Text='1400';$blockQuic.IsChecked=$false;$bypassAppsField.Text='';Click $save;$validation.Text=''
    foreach($theme in @('dark','light')){foreach($language in @('en','tr')){
        $script:settings.theme=$theme;$script:settings.language=$language;Refresh-UI
        for($index=0;$index -lt 4;$index++){Show-Page $index;Pump;Snapshot $form "akislink-$theme-$language-$index.png"}
    }}
    $script:settings.theme='dark';$script:settings.language='en';Refresh-UI;Show-Page 1;$pageHost.ScrollToEnd();Pump;Snapshot $form 'akislink-dark-en-1-bottom.png'
    $script:settings.theme='light';$script:settings.language='en';Refresh-UI;Show-Page 1;$pageHost.ScrollToEnd();Pump;Snapshot $form 'akislink-light-en-1-bottom.png'
    $pageHost.ScrollToHome()
    Show-Page 0;$script:settings.theme='dark';$script:settings.language='en';Refresh-UI
    Click $usbModeBtn;Pump
    $storedUsb=Get-Content -LiteralPath $settingsPath -Raw -Encoding UTF8|ConvertFrom-Json
    if($storedUsb.connectionMode -ne 'usb' -or $wifiFieldsPanel.Visibility -ne 'Collapsed' -or $usbNotice.Visibility -ne 'Visible'){throw 'USB mode toggle failed.'}
    Snapshot $form 'akislink-dark-en-0-usb.png'
    Click $wifiModeBtn;Pump
    if($wifiFieldsPanel.Visibility -ne 'Visible' -or $usbNotice.Visibility -ne 'Collapsed'){throw 'Wi-Fi mode restore failed.'}
    New-TrayPopup
    foreach($phase in @('IDLE','PENDING','ACTIVE')){
        $script:forcedState=$phase;Update-State
        $expected=switch($phase){'IDLE'{T 'Connect' 'Bağlan'}'PENDING'{T 'Cancel connection' 'Bağlantıyı iptal et'}'ACTIVE'{T 'Disconnect' 'Bağlantıyı kes'}}
        if($action.Content -ne $expected -or $script:popupAction.Content -ne $expected){throw 'Connection action or tray state mismatch.'}
        if($phase -eq 'PENDING' -and $save.IsEnabled){throw 'Settings not locked during connection.'}
    }
    $script:forcedState='IDLE';$script:settings.language='en';$script:settings.theme='dark';Refresh-UI;Show-Page 0;Pump;Snapshot $form 'akislink-desktop.png'
    $script:popup.Show();Pump;Snapshot $script:popup 'akislink-tray.png';$script:popup.Hide()
    if($RoutingTest -or $HealthTest){throw 'Use the separate network probes for routing verification.'}
    $form.Close();Write-Output 'PASS: language save, drafts, IPv4/port/MTU/DoH/BypassApps validation, DataSaver/split-tunnel persistence, WLAN/telemetry API, tray/window states, pending lock and 18 EN/TR/theme renders.'
}else{$timer.Start();$form.ShowDialog()|Out-Null}
