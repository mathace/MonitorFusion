using MonitorFusion.Core.Models;

namespace MonitorFusion.Core.Services;

/// <summary>
/// Applies wallpaper image adjustments. Implemented in the App layer (Windows Imaging
/// Component via WPF) so Core keeps no UI framework dependency.
/// </summary>
public interface IImageProcessor
{
    /// <summary>
    /// Reads <paramref name="sourcePath"/>, applies <paramref name="adjustments"/> and writes the
    /// result to <paramref name="outputPath"/>. The output format follows its extension
    /// (.png or .jpg). Throws on failure.
    /// </summary>
    void Process(string sourcePath, ImageAdjustments adjustments, string outputPath);
}
