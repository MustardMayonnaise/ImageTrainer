using System.Management;
using System.Text.RegularExpressions;
using System.Runtime.Versioning;
using ImageTrainer.Models;
using ImageTrainer.Services.Interfaces;
using OpenCvSharp;

namespace ImageTrainer.Services.Implementations;

[SupportedOSPlatform("windows")]
public sealed class CameraDeviceDiscoveryService : ICameraDeviceDiscoveryService
{
    private static readonly Regex HardwareIdRegex = new(@"VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public Task<IReadOnlyList<CameraDeviceInfo>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult<IReadOnlyList<CameraDeviceInfo>>([]);
        }

        try
        {
            var devices = DiscoverWindowsDevices(cancellationToken);
            return Task.FromResult<IReadOnlyList<CameraDeviceInfo>>(devices);
        }
        catch
        {
            return Task.FromResult<IReadOnlyList<CameraDeviceInfo>>([]);
        }
    }

    private static List<CameraDeviceInfo> DiscoverWindowsDevices(CancellationToken cancellationToken)
    {
        var pnPDevices = QueryWmiCameraDevices();
        var openableIndices = ProbeOpenableCameraIndices(cancellationToken);

        var results = new List<CameraDeviceInfo>(pnPDevices.Count);
        for (var i = 0; i < pnPDevices.Count; i++)
        {
            var device = pnPDevices[i];
            int? suggestedIndex = i < openableIndices.Count ? openableIndices[i] : null;

            results.Add(new CameraDeviceInfo
            {
                DisplayName = device.DisplayName,
                PnpDeviceId = device.PnpDeviceId,
                PreferredHardwareId = device.PreferredHardwareId,
                SuggestedCameraIndex = suggestedIndex,
                IsAvailable = suggestedIndex.HasValue
            });
        }

        return results;
    }

    private static List<CameraDeviceInfo> QueryWmiCameraDevices()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Name, Caption, PNPDeviceID, Status, Manufacturer, PNPClass FROM Win32_PnPEntity WHERE PNPClass='Image' OR PNPClass='Camera' OR Name LIKE '%camera%' OR Name LIKE '%webcam%'");

            using var collection = searcher.Get();
            var devices = new List<CameraDeviceInfo>();

            foreach (ManagementObject item in collection)
            {
                var displayName = ReadString(item, "Name")
                    ?? ReadString(item, "Caption")
                    ?? "Camera Device";

                var pnpDeviceId = ReadString(item, "PNPDeviceID");
                var hardwareId = ExtractHardwareId(pnpDeviceId) ?? pnpDeviceId;

                if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(pnpDeviceId))
                {
                    continue;
                }

                devices.Add(new CameraDeviceInfo
                {
                    DisplayName = displayName.Trim(),
                    PnpDeviceId = string.IsNullOrWhiteSpace(pnpDeviceId) ? null : pnpDeviceId.Trim(),
                    PreferredHardwareId = string.IsNullOrWhiteSpace(hardwareId) ? null : hardwareId.Trim()
                });
            }

            return devices
                .GroupBy(x => x.PnpDeviceId ?? x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static List<int> ProbeOpenableCameraIndices(CancellationToken cancellationToken)
    {
        var openableIndices = new List<int>();
        for (var index = 0; index <= 9; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (CanOpenCameraIndex(index))
            {
                openableIndices.Add(index);
            }
        }

        return openableIndices;
    }

    private static bool CanOpenCameraIndex(int index)
    {
        foreach (var api in new[] { VideoCaptureAPIs.DSHOW, VideoCaptureAPIs.MSMF, VideoCaptureAPIs.ANY })
        {
            try
            {
                using var capture = new VideoCapture(index, api);
                if (capture.IsOpened())
                {
                    return true;
                }
            }
            catch
            {
                // Ignore backend-specific failures and continue probing.
            }
        }

        return false;
    }

    private static string? ReadString(ManagementBaseObject item, string propertyName)
    {
        return item[propertyName]?.ToString();
    }

    private static string? ExtractHardwareId(string? pnpDeviceId)
    {
        if (string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            return null;
        }

        var match = HardwareIdRegex.Match(pnpDeviceId);
        return match.Success ? match.Value.ToUpperInvariant() : null;
    }
}
