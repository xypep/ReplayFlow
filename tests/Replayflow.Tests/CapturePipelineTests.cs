using Replayflow.Core;

namespace Replayflow.Tests;

public sealed class CapturePipelineTests
{
    [Fact]
    public void NativeResolution_AddsNoScaler()
    {
        Assert.All(CapturePipeline.Defaults, p => Assert.DoesNotContain("scale", Filter(p, maxHeight: 0)));
    }

    [Fact]
    public void ReducedResolution_IsAppliedByEveryPipeline()
    {
        Assert.All(CapturePipeline.Defaults, p => Assert.Contains("min(ih,1080)", Filter(p, maxHeight: 1080)));
    }

    [Fact]
    public void GpuScaling_CorrectsColourLabels()
    {
        string filter = Filter(CapturePipeline.Defaults[0], maxHeight: 1080);

        Assert.Matches("scale_d3d11=.*,setparams=range=tv:colorspace=smpte170m", filter);
    }

    [Fact]
    public void AllPlaceholders_AreResolved()
    {
        var settings = new AppSettings { MaxHeight = 720 };
        foreach (CapturePipeline pipeline in CapturePipeline.Defaults)
        {
            Assert.DoesNotContain(pipeline.ProbeArguments(settings), a => a.Contains('{'));
            Assert.DoesNotContain(pipeline.RecordArguments(settings, 0, ["out"]), a => a.Contains('{'));
        }
    }

    [Fact]
    public void ConstantQuality_IsLimitedByTheBitrate()
    {
        var settings = new AppSettings { BitrateMbps = 12, ConstantQuality = true };

        Assert.All(CapturePipeline.Defaults, p =>
        {
            string arguments = string.Join(' ', p.RecordArguments(settings, 0, []));
            Assert.Contains("-maxrate 12M -bufsize 24M", arguments);
            Assert.Contains(p.Name.StartsWith("NVENC", StringComparison.Ordinal) ? "-cq 23 -b:v 0" : "-crf 23", arguments);
        });
    }

    [Fact]
    public void FixedBitrate_IsTheAverage()
    {
        var settings = new AppSettings { BitrateMbps = 12, ConstantQuality = false };

        Assert.All(CapturePipeline.Defaults, p =>
            Assert.Contains("-b:v 12M -maxrate 18M -bufsize 24M", string.Join(' ', p.RecordArguments(settings, 0, []))));
    }

    private static string Filter(CapturePipeline pipeline, int maxHeight)
    {
        List<string> arguments = [.. pipeline.RecordArguments(new AppSettings { MaxHeight = maxHeight }, 0, ["out"])];
        return arguments[arguments.IndexOf("-filter_complex") + 1];
    }
}
