using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HidLibrary;
using Jint;
using XenRGB.Core.Devices;
using XenRGB.Core.Engine;
using XenRGB.SDK;

namespace XenRGB.Devices.NativeJs;

public class NativeJsDevice : IRgbDevice
{
    public string ProviderId => "native-js";
    public string Id { get; }
    public string Name { get; }
    public RgbDeviceType DeviceType { get; private set; }
    public IReadOnlyList<LedCoordinate> LedCoordinates { get; }

    public DeviceConnectionState ConnectionState { get; set; } = DeviceConnectionState.Connected;
    public bool IsEnabled { get; set; } = true;
    public float Brightness { get; set; } = 1.0f;
    public RgbColor[] CurrentColors { get; }

    public DeviceFrameThrottler Throttler { get; }
    public long TransmissionCount { get; private set; }

    private readonly IHidDevice _hidDevice;
    private readonly Engine _engine;
    private readonly DeviceContext _context;
    private readonly byte[] _rgbBuffer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Action _renderFunc;
    private readonly object _renderLock = new();

    public NativeJsDevice(IHidDevice hidDevice, string scriptContent, string name, RgbDeviceType type)
    {
        _hidDevice = hidDevice;
        Id = $"js-{hidDevice.Attributes.VendorId:X4}-{hidDevice.Attributes.ProductId:X4}-{hidDevice.DevicePath}";
        Name = name;
        DeviceType = type;

        _context = new DeviceContext(hidDevice, msg => Debug.WriteLine($"[JS {Name}] {msg}"));
        _engine = new Engine(cfg => cfg.AllowClr());
        _context.Engine = _engine;

        _engine.SetValue("device", _context);
        _engine.SetValue("LightingMode", "");
        _engine.SetValue("forcedColor", "");
        _engine.SetValue("advancedMode", false);
        _engine.SetValue("shutdownColor", "#000000");
        _engine.Execute("var systeminfo = { GetBiosInfo: function() { return { version: '1.A0' }; }, GetMotherboardInfo: function() { return { model: 'PRO Z690-A WIFI DDR4(MS-7D25)', manufacturer: 'Micro-Star International Co., Ltd.' }; }, GetMotherboardName: function() { return 'PRO Z690-A WIFI DDR4(MS-7D25)'; } };");
        _engine.Execute("var Assert = { fail: function() {}, softIsDefined: function() {} };");
        _engine.Execute("var permissions = { setCallback: function() {}, permissions: function() { return { 'lighting': true }; } };");
        _engine.Execute("var console = { log: function() {}, warn: function() {}, error: function() {}, info: function() {} };");

        // Strip 'export ' and other ES module syntax for Jint compatibility
        string sanitizedScript = scriptContent
            .Replace("export function ", "function ")
            .Replace("export const ", "const ")
            .Replace("export var ", "var ")
            .Replace("export let ", "let ")
            .Replace("export class ", "class ");
        sanitizedScript = System.Text.RegularExpressions.Regex.Replace(sanitizedScript, @"^import\s+.*$", "", System.Text.RegularExpressions.RegexOptions.Multiline);

        // Execute the plugin script
        _engine.Execute(sanitizedScript);

        // Detect device type from JS plugin
        try
        {
            string dtStr = "";
            try { dtStr = _engine.Invoke("DeviceType").AsString(); }
            catch { try { dtStr = _engine.GetValue("DeviceType").AsString(); } catch { } }

            if (!string.IsNullOrEmpty(dtStr))
            {
                DeviceType = dtStr.ToLowerInvariant() switch
                {
                    "keyboard" => RgbDeviceType.Keyboard,
                    "mouse" => RgbDeviceType.Mouse,
                    "mousepad" => RgbDeviceType.LedStrip,
                    "motherboard" => RgbDeviceType.Motherboard,
                    "gpu" => RgbDeviceType.Motherboard,
                    "cooler" => RgbDeviceType.LedStrip,
                    "lightbar" => RgbDeviceType.Lightbar,
                    _ => DeviceType
                };
            }
        }
        catch { }

        if (DeviceType == RgbDeviceType.Motherboard &&
            (Name.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
             Name.Contains("Alloy", StringComparison.OrdinalIgnoreCase) ||
             Name.Contains("Origins", StringComparison.OrdinalIgnoreCase)))
        {
            DeviceType = RgbDeviceType.Keyboard;
        }

        // Call Initialize if it exists
        try
        {
            var init = _engine.GetValue("Initialize");
            if (!init.IsUndefined())
            {
                _engine.Invoke("Initialize");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[JS Init Error {Name}] {ex.Message}");
        }

        // Try to bind Render function
        _renderFunc = () =>
        {
            try
            {
                _engine.Invoke("Render");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[JS Render Error {Name}] {ex.Message}");
            }
        };

        // Query LED Layout after script initialization
        var names = new List<string>();
        try
        {
            var res = _engine.Invoke("LedNames");
            if (res.IsArray())
            {
                var arr = res.AsArray();
                for (uint i = 0; i < arr.Length; i++)
                    names.Add(arr.Get(i.ToString()).AsString());
            }
        }
        catch
        {
            try
            {
                var vLedNames = _engine.GetValue("vLedNames");
                if (vLedNames.IsArray())
                {
                    var arr = vLedNames.AsArray();
                    for (uint i = 0; i < arr.Length; i++)
                        names.Add(arr.Get(i.ToString()).AsString());
                }
            }
            catch { }
        }

        var positions = new List<(int x, int y)>();
        try
        {
            var res = _engine.Invoke("LedPositions");
            if (res.IsArray())
            {
                var arr = res.AsArray();
                for (uint i = 0; i < arr.Length; i++)
                {
                    var pt = arr.Get(i.ToString()).AsArray();
                    int px = (int)pt.Get("0").AsNumber();
                    int py = (int)pt.Get("1").AsNumber();
                    positions.Add((px, py));
                }
            }
        }
        catch
        {
            try
            {
                var vLedPositions = _engine.GetValue("vLedPositions");
                if (vLedPositions.IsArray())
                {
                    var arr = vLedPositions.AsArray();
                    for (uint i = 0; i < arr.Length; i++)
                    {
                        var pt = arr.Get(i.ToString()).AsArray();
                        int px = (int)pt.Get("0").AsNumber();
                        int py = (int)pt.Get("1").AsNumber();
                        positions.Add((px, py));
                    }
                }
            }
            catch { }
        }

        int width = 1, height = 1;
        try
        {
            var szRes = _engine.Invoke("Size");
            if (szRes.IsArray())
            {
                var arr = szRes.AsArray();
                width = Math.Max(1, (int)arr.Get("0").AsNumber());
                height = Math.Max(1, (int)arr.Get("1").AsNumber());
            }
        }
        catch { }

        int totalLeds = Math.Max(names.Count, positions.Count);
        if (totalLeds == 0) totalLeds = 1;

        var coords = new List<LedCoordinate>();
        var mappings = new List<(int x, int y, string name, int index)>();

        if (DeviceType == RgbDeviceType.Motherboard)
        {
            // Onboard LEDs (e.g. 6 LEDs on Pro Z690-A)
            for (int i = 0; i < totalLeds; i++)
            {
                string ledName = i < names.Count ? names[i] : $"Onboard LED {i + 1}";
                int px = i < positions.Count ? positions[i].x : i;
                int py = i < positions.Count ? positions[i].y : 0;
                float normX = 0.12f;
                float normY = 0.16f + ((float)i / Math.Max(totalLeds - 1, 1)) * 0.45f;

                coords.Add(new LedCoordinate(i, normX, normY, ledName));
                mappings.Add((px, py, ledName, i));
            }

            int currIdx = coords.Count;

            // ARGB Header 1: Case ARGB Hub (e.g. Zalman Z9 Iceberg 6 fans wired in parallel to hub)
            // Stock fans have 8 ARGB LEDs. All 6 fans are physically connected to the hub in parallel,
            // meaning the controller outputs 8 addressable LEDs which replicate identically across all 6 fans.
            const int hubLeds = 8;
            for (int ledInFan = 0; ledInFan < hubLeds; ledInFan++)
            {
                // Circular layout around fan ring (0 at top, clockwise)
                float angle = (float)(ledInFan * 2.0 * Math.PI / hubLeds - Math.PI / 2.0);

                float centerX = 0.58f;
                float centerY = 0.50f;
                float radiusX = 0.32f;
                float radiusY = 0.17f;

                float normX = Math.Clamp(centerX + radiusX * MathF.Cos(angle), 0.02f, 0.98f);
                float normY = Math.Clamp(centerY + radiusY * MathF.Sin(angle), 0.02f, 0.98f);

                coords.Add(new LedCoordinate(currIdx, normX, normY, $"ARGB 1 (Fan Ring) - LED {ledInFan + 1}"));
                currIdx++;
            }

            // Pad the remaining 52 LEDs on ARGB 1 buffer (slots 9..60) to the center so they don't distort canvas
            for (int k = hubLeds; k < 60; k++)
            {
                coords.Add(new LedCoordinate(currIdx, 0.58f, 0.50f, $"ARGB 1 - Unused {k + 1}"));
                currIdx++;
            }

            // ARGB Header 2 (e.g. Inner Hub / Blades / AIO pump on JRainbow2) - 60 LEDs (20 per fan)
            const int ledsPerFan = 20;
            for (int k = 0; k < 60; k++)
            {
                int fanIdx = Math.Min(k / ledsPerFan, 2);
                int ledInFan = k % ledsPerFan;
                float angle = (float)(ledInFan * 2.0 * Math.PI / ledsPerFan - Math.PI / 2.0);

                float centerX = 0.58f;
                float centerY = 0.20f + fanIdx * 0.30f;
                float radiusX = 0.11f;
                float radiusY = 0.06f;

                float normX = Math.Clamp(centerX + radiusX * MathF.Cos(angle), 0.02f, 0.98f);
                float normY = Math.Clamp(centerY + radiusY * MathF.Sin(angle), 0.02f, 0.98f);

                coords.Add(new LedCoordinate(currIdx, normX, normY, $"ARGB 2 (Fan {fanIdx + 1}) - Hub {ledInFan + 1}"));
                currIdx++;
            }

            // 12V RGB Header
            coords.Add(new LedCoordinate(currIdx, 0.12f, 0.80f, "12V RGB Header"));
            currIdx++;

            totalLeds = currIdx;
        }
        else
        {
            // Direct matrix devices (Keyboards, etc.)
            for (int i = 0; i < totalLeds; i++)
            {
                string ledName = i < names.Count ? names[i] : $"LED {i + 1}";
                int px = i < positions.Count ? positions[i].x : i;
                int py = i < positions.Count ? positions[i].y : 0;

                float normX = width > 1 ? (float)px / (width - 1) : 0.5f;
                float normY = height > 1 ? (float)py / (height - 1) : 0.5f;

                coords.Add(new LedCoordinate(i, normX, normY, ledName));
                mappings.Add((px, py, ledName, i));
            }
        }

        LedCoordinates = coords;
        LedCount = totalLeds;
        CurrentColors = new RgbColor[totalLeds];
        _rgbBuffer = new byte[totalLeds * 3];

        _context.SetLedMapping(mappings);

        Throttler = new DeviceFrameThrottler(TimeSpan.FromSeconds(1.0), null, 2);
    }

    public int LedCount { get; }

    public Task SetPowerAsync(bool isOn, CancellationToken ct = default)
    {
        lock (_renderLock)
        {
            if (isOn)
            {
                try
                {
                    var init = _engine.GetValue("Initialize");
                    if (!init.IsUndefined())
                    {
                        _engine.Invoke("Initialize");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[JS Re-Init Error {Name}] {ex.Message}");
                }

                Throttler.Reset();
            }
            else
            {
                try
                {
                    var shutdown = _engine.GetValue("Shutdown");
                    if (!shutdown.IsUndefined())
                    {
                        _engine.Invoke("Shutdown", true);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[JS Shutdown Error {Name}] {ex.Message}");
                }

                Array.Fill(CurrentColors, RgbColor.Black);
                Array.Clear(_rgbBuffer, 0, _rgbBuffer.Length);
                _context.UpdateColors(_rgbBuffer);

                try
                {
                    _renderFunc();
                }
                catch { }

                Throttler.Reset();
            }
        }

        return Task.CompletedTask;
    }

    public Task UpdateLedsAsync(ReadOnlyMemory<RgbColor> colors, CancellationToken ct = default)
    {
        var span = colors.Span;
        int count = Math.Min(LedCount, span.Length);

        // Fast dirty-check before acquiring render lock
        bool dirty = Throttler.ShouldTransmit(span);
        if (!dirty) return Task.CompletedTask;

        lock (_renderLock)
        {
            span[..count].CopyTo(CurrentColors.AsSpan(0, count));
            for (int i = 0; i < count; i++)
            {
                _rgbBuffer[i * 3 + 0] = span[i].R;
                _rgbBuffer[i * 3 + 1] = span[i].G;
                _rgbBuffer[i * 3 + 2] = span[i].B;
            }

            _context.UpdateColors(_rgbBuffer);

            try
            {
                _renderFunc();
                Throttler.MarkTransmitted(CurrentColors.AsSpan(0, count));
                TransmissionCount++;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[JS Render Error {Name}] {ex.Message}");
            }
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _hidDevice?.CloseDevice();
    }
}
