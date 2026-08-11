# `src/CurveAlign.Cloud.Api/Security/DeviceTuningCurveProtocol.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string ComputePayloadSha256(
        DeviceTuningCurveSet? curveSet)
    {
        var fields = new List<string>
        {
            PayloadDomain,
        };
        if (curveSet is null)
        {
            fields.Add("curveSet:-");
        }
        else
        {
            fields.Add("curveSet:present");
            AddSeries(fields, "zeroOffset", curveSet.ZeroOffset);
            AddSeries(fields, "aligned", curveSet.Aligned);
            AddSeries(fields, "alignedMinus8", curveSet.AlignedMinus8);
        }

        return Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(string.Join('\n', fields))))
            .ToLowerInvariant();
    }

    private static void AddSeries(
        List<string> fields,
        string wireName,
        DeviceTuningCurveSeries series)
    {
        fields.Add($"series:{wireName}:{series.Phase}:" +
            Number(series.RequestedOffsetDelta));
        fields.Add("offsets:" + string.Join(',', series.Offsets.Select(
            offset => $"{Number(offset.CoreIndex)}:{Number(offset.Offset)}")));
        fields.Add("points:" + string.Join(',', series.Points.Select(
            point => $"{Number(point.FmaxMhz)}:" +
                Number(point.RepresentativeMicrovolts))));
    }
```
