# PhoneBox fork: the phone becomes a real monitor below the main one (Virtual Display Driver, open source,
# github.com/VirtualDrivers/Virtual-Display-Driver). Installs the driver with one 2340x1080 monitor. Log: monitor-setup.log
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Start-Transcript -Path (Join-Path $PSScriptRoot 'monitor-setup.log') -Force | Out-Null
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$tmp = Join-Path $env:TEMP 'phonebox-vdd'
$ok = $true
try {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $tmp | Out-Null

    Write-Host '[1/5] Настройки экрана телефона (2340x1080)...'
    New-Item -ItemType Directory -Path 'C:\VirtualDisplayDriver' -Force | Out-Null
    $xml = @'
<?xml version='1.0' encoding='utf-8'?>
<!-- ===============================================================================
     Virtual Display Driver (HDR) - Minimal Configuration File
     Contains ONLY functional settings (unused settings removed)
     
     Original file contained 63 settings, this minimal version contains 52 functional settings
     Generated: August 16, 2025 based on driver code analysis
     =============================================================================== -->
<vdd_settings>

    <!-- === BASIC DRIVER CONFIGURATION === -->
    <monitors>
        <count>1</count>
    </monitors>

    <gpu>
        <friendlyname>default</friendlyname>
    </gpu>

    <!-- === RESOLUTION CONFIGURATION === -->
    <global>
        <g_refresh_rate>60</g_refresh_rate>
    </global>

    <resolutions>
        <resolution>
            <width>2340</width>
            <height>1080</height>
            <refresh_rate>60</refresh_rate>
        </resolution>
    </resolutions>

    <!-- === LOGGING CONFIGURATION === -->
    <logging>
        <SendLogsThroughPipe>true</SendLogsThroughPipe>
        <logging>false</logging>
        <debuglogging>false</debuglogging> <!-- WARNING: Debug logging creates large files -->
    </logging>

    <!-- === COLOR FORMAT CONFIGURATION === -->
    <colour>
        <SDR10bit>false</SDR10bit>
        <HDRPlus>false</HDRPlus>
        <ColourFormat>RGB</ColourFormat> <!-- Options: RGB, YCbCr444, YCbCr422, YCbCr420 -->
    </colour>

    <!-- === CURSOR CONFIGURATION === -->
    <cursor>
        <HardwareCursor>true</HardwareCursor>
        <CursorMaxX>128</CursorMaxX>
        <CursorMaxY>128</CursorMaxY>
        <AlphaCursorSupport>true</AlphaCursorSupport>
        <!-- NOTE: XorCursorSupportLevel has implementation bug - loaded but not used -->
        <XorCursorSupportLevel>2</XorCursorSupportLevel>
    </cursor>

    <!-- === CUSTOM EDID CONFIGURATION === -->
    <edid>
        <CustomEdid>false</CustomEdid>       <!-- Use custom "user_edid.bin" file -->
        <CustomDisplayId>false</CustomDisplayId>
        <PreventSpoof>false</PreventSpoof>   <!-- Prevent manufacturer ID spoofing -->
        <EdidCeaOverride>false</EdidCeaOverride> <!-- Override CEA extension block -->
    </edid>

    <iddcx>
        <D3D12SwapChain>true</D3D12SwapChain>
        <VirtualI2c>false</VirtualI2c>
        <StaticDesktopReencodeFrameCount>0</StaticDesktopReencodeFrameCount>
    </iddcx>

    <!-- === EDID INTEGRATION SYSTEM === -->
    <edid_integration>
        <enabled>false</enabled>                                   <!-- DISABLED: Enable when you have monitor_profile.xml -->
        <auto_configure_from_edid>false</auto_configure_from_edid> <!-- Auto-apply monitor_profile.xml -->
        <edid_profile_path>EDID/monitor_profile.xml</edid_profile_path>
        <override_manual_settings>false</override_manual_settings> <!-- false = manual settings take priority -->
        <fallback_on_error>true</fallback_on_error>                <!-- Use manual settings if EDID fails -->
    </edid_integration>

    <!-- === HDR CONFIGURATION === -->
    <hdr_advanced>
        <hdr10_static_metadata>
            <enabled>false</enabled>                               <!-- DISABLED: Enable for HDR10 support -->
            <max_display_mastering_luminance>1000.0</max_display_mastering_luminance>
            <min_display_mastering_luminance>0.05</min_display_mastering_luminance>
            <max_content_light_level>1000</max_content_light_level>
            <max_frame_avg_light_level>400</max_frame_avg_light_level>
        </hdr10_static_metadata>
        <color_primaries>
            <enabled>false</enabled>       <!-- DISABLED: Enable for custom color primaries -->
            <red_x>0.640</red_x>           <!-- sRGB color space (safe defaults) -->
            <red_y>0.330</red_y>
            <green_x>0.300</green_x>
            <green_y>0.600</green_y>
            <blue_x>0.150</blue_x>
            <blue_y>0.060</blue_y>
            <white_x>0.3127</white_x>      <!-- D65 white point -->
            <white_y>0.3290</white_y>
        </color_primaries>
        <color_space>
            <enabled>false</enabled>                           <!-- DISABLED: Enable for advanced gamma -->
            <gamma_correction>2.2</gamma_correction>           <!-- Standard sRGB gamma -->
            <primary_color_space>sRGB</primary_color_space>    <!-- Safe default: sRGB -->
            <enable_matrix_transform>false</enable_matrix_transform>
        </color_space>
    </hdr_advanced>

    <!-- === AUTO RESOLUTION SYSTEM === -->
    <auto_resolutions>
        <enabled>false</enabled>                   <!-- DISABLED: Enable for EDID mode generation -->
        <source_priority>manual</source_priority>  <!-- Use manual resolutions only by default -->
        <edid_mode_filtering>
            <min_refresh_rate>24</min_refresh_rate>
            <max_refresh_rate>240</max_refresh_rate>
            <exclude_fractional_rates>false</exclude_fractional_rates>
            <min_resolution_width>640</min_resolution_width>
            <min_resolution_height>480</min_resolution_height>
            <max_resolution_width>7680</max_resolution_width>
            <max_resolution_height>4320</max_resolution_height>
        </edid_mode_filtering>
        <preferred_mode>
            <use_edid_preferred>false</use_edid_preferred> <!-- Use manual preferred mode -->
            <fallback_width>2340</fallback_width>
            <fallback_height>1080</fallback_height>
            <fallback_refresh>60</fallback_refresh>
        </preferred_mode>
    </auto_resolutions>

    <!-- === ADVANCED COLOR PROCESSING === -->
    <color_advanced>
        <bit_depth_management>
            <auto_select_from_color_space>false</auto_select_from_color_space> <!-- Manual control -->
            <force_bit_depth>8</force_bit_depth>    <!-- Safe default: 8-bit -->
            <fp16_surface_support>true</fp16_surface_support> <!-- Keep enabled for compatibility -->
        </bit_depth_management>
        <color_format_extended>
            <!-- NOTE: wide_color_gamut and hdr_tone_mapping are loaded but not implemented -->
            <sdr_white_level>80.0</sdr_white_level>         <!-- Standard SDR white level -->
        </color_format_extended>
    </color_advanced>

    <!-- === REMOVED SECTIONS ===
    
    The following sections were present in the original vdd_settings.xml but have been 
    removed because they are loaded but never used in the driver:
    
    1. monitor_emulation (8 settings) - All settings loaded but unused
       - enabled, emulate_physical_dimensions, physical_width_mm, physical_height_mm
       - manufacturer_emulation/enabled, manufacturer_name, model_name, serial_number
       
    2. color_format_extended partial (2 settings) - Loaded but unused  
       - wide_color_gamut, hdr_tone_mapping
       
    Driver uses hardcoded values instead of these XML settings.
    === -->

</vdd_settings>

'@
    Set-Content -Path 'C:\VirtualDisplayDriver\vdd_settings.xml' -Value $xml -Encoding UTF8

    Write-Host '[2/5] Скачиваю драйвер...'
    $headers = @{ 'User-Agent' = 'PhoneBox' }
    $driverUrl = 'https://github.com/VirtualDrivers/Virtual-Display-Driver/releases/download/25.7.23/VirtualDisplayDriver-x86.Driver.Only.zip'
    try {
        $rel = Invoke-RestMethod -Headers $headers 'https://api.github.com/repos/VirtualDrivers/Virtual-Display-Driver/releases/latest'
        $a = $rel.assets | Where-Object { $_.name -like '*Driver.Only.zip' -and $_.name -notlike '*ARM*' } | Select-Object -First 1
        if ($a) { $driverUrl = $a.browser_download_url }
    } catch { }
    $nefUrl = 'https://github.com/nefarius/nefcon/releases/download/v1.14.0/nefcon_v1.14.0.zip'
    try {
        $rel = Invoke-RestMethod -Headers $headers 'https://api.github.com/repos/nefarius/nefcon/releases/latest'
        $a = $rel.assets | Where-Object { $_.name -like 'nefcon_*.zip' } | Select-Object -First 1
        if ($a) { $nefUrl = $a.browser_download_url }
    } catch { }
    Write-Host "   $driverUrl"
    Invoke-WebRequest -UseBasicParsing -Uri $driverUrl -OutFile "$tmp\driver.zip"
    Invoke-WebRequest -UseBasicParsing -Uri $nefUrl -OutFile "$tmp\nefcon.zip"
    Expand-Archive "$tmp\driver.zip" -DestinationPath "$tmp\driver" -Force
    Expand-Archive "$tmp\nefcon.zip" -DestinationPath "$tmp\nefcon" -Force
    $inf = Get-ChildItem "$tmp\driver" -Recurse -Filter 'MttVDD.inf' | Select-Object -First 1
    $cat = Get-ChildItem "$tmp\driver" -Recurse -Filter '*.cat' | Select-Object -First 1
    $nef = Get-ChildItem "$tmp\nefcon" -Recurse -Filter 'nefconw.exe' | Where-Object { $_.FullName -match 'x64' } | Select-Object -First 1
    if (-not $inf -or -not $nef) { throw 'в архиве драйвера нет нужных файлов' }

    Write-Host '[3/5] Доверяю подписи драйвера...'
    if ($cat) {
        $certs = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2Collection
        $certs.Import([IO.File]::ReadAllBytes($cat.FullName))
        foreach ($c in $certs) {
            $f = Join-Path $tmp "$($c.Thumbprint).cer"
            [IO.File]::WriteAllBytes($f, $c.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
            Import-Certificate -FilePath $f -CertStoreLocation 'Cert:\LocalMachine\TrustedPublisher' | Out-Null
        }
    }

    Write-Host '[4/5] Устанавливаю драйвер...'
    $existing = Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -in @('Virtual Display Driver', 'IddSampleDriver Device HDR') }
    if (-not $existing) {
        Push-Location $inf.DirectoryName
        & $nef.FullName install $inf.FullName 'Root\MttVDD'
        Pop-Location
        Start-Sleep -Seconds 8
    }

    Write-Host '[5/5] Перезапускаю экран с новыми настройками...'
    $dev = Get-PnpDevice -Class Display -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -in @('Virtual Display Driver', 'IddSampleDriver Device HDR') } | Select-Object -First 1
    if (-not $dev) { throw 'драйвер не появился в системе' }
    $dev | Disable-PnpDevice -Confirm:$false
    Start-Sleep -Seconds 2
    $dev | Enable-PnpDevice -Confirm:$false
    Start-Sleep -Seconds 3
}
catch {
    Write-Host "ОШИБКА: $($_.Exception.Message)"
    $ok = $false
}
finally { Stop-Transcript | Out-Null }
if ($ok) {
    Write-Host ''
    Write-Host 'Готово. Агент сам поставит новый экран под основной.'
    Write-Host 'Осталось один раз: Параметры -> Система -> Дисплей -> выбери экран телефона -> Масштаб 200%.'
}
Read-Host 'Нажми Enter, чтобы закрыть'
