using System.Runtime.CompilerServices;

namespace AutoBotJazzRoblox.Core;

public static unsafe class ColorDetector
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void RgbToHsv(byte r, byte g, byte b, out float h, out float s, out float v)
    {
        float rf = r * (1f / 255f);
        float gf = g * (1f / 255f);
        float bf = b * (1f / 255f);

        float max = rf > gf ? (rf > bf ? rf : bf) : (gf > bf ? gf : bf);
        float min = rf < gf ? (rf < bf ? rf : bf) : (gf < bf ? gf : bf);
        float delta = max - min;

        v = max;
        s = max > 0.0001f ? delta / max : 0f;

        if (delta <= 0.0001f)
        {
            h = 0f;
            return;
        }

        if (max == rf)
        {
            h = 60f * (((gf - bf) / delta) % 6f);
        }
        else if (max == gf)
        {
            h = 60f * (((bf - rf) / delta) + 2f);
        }
        else
        {
            h = 60f * (((rf - gf) / delta) + 4f);
        }

        if (h < 0f) h += 360f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool MatchesHue(float h, float min, float max)
    {
        return min <= max
            ? (h >= min && h <= max)
            : (h >= min || h <= max);
    }

    public static void AnalyzeLane(
        byte* basePtr,
        int stride,
        int localX,
        int localY,
        int imageWidth,
        int imageHeight,
        LaneConfig lane,
        out float headRatio,
        out float tailRatio)
    {
        int halfW = Math.Max(1, lane.SampleWidth / 2);
        int halfH = Math.Max(1, lane.SampleHeight / 2);

        int xStart = Math.Max(0, localX - halfW);
        int xEnd = Math.Min(imageWidth - 1, localX + halfW);
        int yStart = Math.Max(0, localY - halfH);
        int yEnd = Math.Min(imageHeight - 1, localY + halfH);

        int spanW = xEnd - xStart + 1;
        int spanH = yEnd - yStart + 1;
        if (spanW <= 0 || spanH <= 0)
        {
            headRatio = 0f;
            tailRatio = 0f;
            return;
        }

        int headTotal = 0;
        int headHits = 0;

        Span<int> colTailHits = spanW <= 64 ? stackalloc int[spanW] : new int[spanW];
        colTailHits.Clear();

        for (int y = yStart; y <= yEnd; y++)
        {
            byte* row = basePtr + y * stride;
            for (int x = xStart; x <= xEnd; x++)
            {
                int offset = x * 4;
                byte b = row[offset];
                byte g = row[offset + 1];
                byte r = row[offset + 2];

                RgbToHsv(r, g, b, out float h, out float s, out float v);
                bool hueOk = MatchesHue(h, lane.HueMin, lane.HueMax);

                headTotal++;
                if (hueOk && s >= lane.HeadMinSat && v >= lane.HeadMinVal)
                {
                    headHits++;
                }

                if (hueOk && s >= lane.TailMinSat && v >= lane.TailMinVal)
                {
                    colTailHits[x - xStart]++;
                }
            }
        }

        headRatio = headTotal > 0 ? (float)headHits / headTotal : 0f;

        // Best 3px-wide vertical strip for thin/slightly off-center hold tails
        float bestTailRatio = 0f;
        if (spanW <= 3)
        {
            int sum = 0;
            for (int i = 0; i < spanW; i++) sum += colTailHits[i];
            bestTailRatio = (float)sum / (spanW * spanH);
        }
        else
        {
            int windowPixels = 3 * spanH;
            for (int i = 0; i <= spanW - 3; i++)
            {
                int sum = colTailHits[i] + colTailHits[i + 1] + colTailHits[i + 2];
                float ratio = (float)sum / windowPixels;
                if (ratio > bestTailRatio) bestTailRatio = ratio;
            }
        }

        tailRatio = bestTailRatio;
    }

    public static bool DetectNoteAtLine(
        byte* basePtr,
        int stride,
        int imageWidth,
        int imageHeight,
        int localX,
        int localY,
        int sideOffset,
        float minDeltaLuma,
        bool isHeadCheck,
        LaneConfig lane)
    {
        if (localY < 1 || localY >= imageHeight - 1) return false;
        if (localX - sideOffset < 1 || localX + sideOffset >= imageWidth - 1) return false;

        SampleBlock3x3(basePtr, stride, localX - sideOffset, localY, out _, out _, out _, out float lLuma);
        SampleBlock3x3(basePtr, stride, localX + sideOffset, localY, out _, out _, out _, out float rLuma);
        float bgLuma = (lLuma + rLuma) * 0.5f;

        float minSat = isHeadCheck
            ? Math.Max(0.12f, lane.HeadMinSat * 0.75f)
            : Math.Max(0.08f, lane.TailMinSat * 0.65f);
        float minVal = isHeadCheck
            ? Math.Max(0.35f, lane.HeadMinVal * 0.80f)
            : Math.Max(0.30f, lane.TailMinVal * 0.80f);

        float bilateralMin = minDeltaLuma * 0.55f;
        int cxStart = Math.Max(1, localX - 4);
        int cxEnd = Math.Min(imageWidth - 2, localX + 4);

        for (int cx = cxStart; cx <= cxEnd; cx++)
        {
            SampleBlock3x3(basePtr, stride, cx, localY, out float cR, out float cG, out float cB, out float cLuma);
            float dLuma = cLuma - bgLuma;
            if (dLuma < minDeltaLuma) continue;
            if (cLuma - lLuma < bilateralMin || cLuma - rLuma < bilateralMin) continue;

            byte br = (byte)Math.Clamp((int)MathF.Round(cR), 0, 255);
            byte bg = (byte)Math.Clamp((int)MathF.Round(cG), 0, 255);
            byte bb = (byte)Math.Clamp((int)MathF.Round(cB), 0, 255);
            RgbToHsv(br, bg, bb, out float h, out float s, out float v);

            if (!MatchesHue(h, lane.HueMin, lane.HueMax) || s < minSat || v < minVal)
            {
                continue;
            }

            if (isHeadCheck && localY >= 3)
            {
                SampleBlock3x3(basePtr, stride, cx, localY - 2, out float uR, out float uG, out float uB, out float uLuma);
                if (uLuma - bgLuma < minDeltaLuma * 0.65f) continue;

                byte ubr = (byte)Math.Clamp((int)MathF.Round(uR), 0, 255);
                byte ubg = (byte)Math.Clamp((int)MathF.Round(uG), 0, 255);
                byte ubb = (byte)Math.Clamp((int)MathF.Round(uB), 0, 255);
                RgbToHsv(ubr, ubg, ubb, out float uh, out float us, out float uv);
                if (!MatchesHue(uh, lane.HueMin, lane.HueMax) || us < minSat * 0.85f || uv < minVal * 0.85f)
                {
                    continue;
                }
            }

            return true;
        }

        return false;
    }

    public static bool DetectTailAtPoint(
        byte* basePtr,
        int stride,
        int imageWidth,
        int imageHeight,
        int localX,
        int localY,
        int sideOffset,
        float minDeltaLuma,
        LaneConfig lane)
    {
        if (localY < 1 || localY >= imageHeight - 1) return false;
        if (localX - sideOffset < 1 || localX + sideOffset >= imageWidth - 1) return false;

        SampleBlock3x3(basePtr, stride, localX - sideOffset, localY, out float lR, out float lG, out float lB, out float lLuma);
        SampleBlock3x3(basePtr, stride, localX + sideOffset, localY, out float rR, out float rG, out float rB, out float rLuma);
        float bgLuma = (lLuma + rLuma) * 0.5f;

        float minSat = Math.Max(0.08f, lane.TailMinSat * 0.65f);
        float minVal = Math.Max(0.30f, lane.TailMinVal * 0.80f);

        float bilateralMin = minDeltaLuma * 0.55f;
        int cxStart = Math.Max(1, localX - 4);
        int cxEnd = Math.Min(imageWidth - 2, localX + 4);

        for (int cx = cxStart; cx <= cxEnd; cx++)
        {
            SampleBlock3x3(basePtr, stride, cx, localY, out float cR, out float cG, out float cB, out float cLuma);
            float dLuma = cLuma - bgLuma;
            if (dLuma < minDeltaLuma) continue;
            if (cLuma - lLuma < bilateralMin || cLuma - rLuma < bilateralMin) continue;

            byte br = (byte)Math.Clamp((int)MathF.Round(cR), 0, 255);
            byte bg = (byte)Math.Clamp((int)MathF.Round(cG), 0, 255);
            byte bb = (byte)Math.Clamp((int)MathF.Round(cB), 0, 255);
            RgbToHsv(br, bg, bb, out float h, out float s, out float v);

            if (!MatchesHue(h, lane.HueMin, lane.HueMax) || s < minSat || v < minVal)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    public static (bool tailAtHit, bool tailProbe1, bool tailProbe2) AnalyzeLookAheadHold(
        byte* basePtr,
        int stride,
        int imageWidth,
        int imageHeight,
        int hitLocalX,
        int hitLocalY,
        float laneSpacing,
        float minDeltaLuma,
        LaneConfig lane)
    {
        int sideOffset = Math.Clamp((int)MathF.Round(laneSpacing * 0.22f), 14, 38);
        int dy1 = (int)MathF.Round(laneSpacing * 0.28f);
        int dy2 = (int)MathF.Round(laneSpacing * 0.48f);

        bool atHit = DetectTailAtPoint(basePtr, stride, imageWidth, imageHeight, hitLocalX, hitLocalY, sideOffset, minDeltaLuma, lane);
        bool probe1 = DetectTailAtPoint(basePtr, stride, imageWidth, imageHeight, hitLocalX, hitLocalY - dy1, sideOffset, minDeltaLuma, lane);
        bool probe2 = DetectTailAtPoint(basePtr, stride, imageWidth, imageHeight, hitLocalX, hitLocalY - dy2, sideOffset, minDeltaLuma, lane);

        return (atHit, probe1, probe2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SampleBlock3x3(
        byte* basePtr,
        int stride,
        int cx,
        int cy,
        out float avgR,
        out float avgG,
        out float avgB,
        out float avgLuma)
    {
        int sumR = 0, sumG = 0, sumB = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            byte* row = basePtr + (cy + dy) * stride;
            for (int dx = -1; dx <= 1; dx++)
            {
                int offset = (cx + dx) * 4;
                sumB += row[offset];
                sumG += row[offset + 1];
                sumR += row[offset + 2];
            }
        }

        const float inv = 1f / 9f;
        avgR = sumR * inv;
        avgG = sumG * inv;
        avgB = sumB * inv;
        avgLuma = 0.299f * avgR + 0.587f * avgG + 0.114f * avgB;
    }

    public static bool IsPlayfieldVisible(
        byte* basePtr,
        int stride,
        int imageWidth,
        int imageHeight,
        int originX,
        int originY,
        LaneConfig[] lanes)
    {
        if (lanes.Length < 4) return false;

        int detectedMidpoints = 0;

        for (int k = 0; k < 3; k++)
        {
            int midX = ((lanes[k].X + lanes[k + 1].X) / 2) - originX;
            int midY = ((lanes[k].Y + lanes[k + 1].Y) / 2) - originY;

            int xStart = Math.Max(0, midX - 2);
            int xEnd = Math.Min(imageWidth - 1, midX + 2);
            if (xEnd < xStart) continue;

            int yMin = Math.Max(6, midY - 10);
            int yMax = Math.Min(imageHeight - 7, midY + 10);
            if (yMax < yMin) continue;

            bool foundLine = false;
            for (int y = yMin; y <= yMax; y++)
            {
                SampleHorizontalAverage(basePtr, stride, xStart, xEnd, y, out float r, out float g, out float b, out float luma);
                if (r >= 155f && g >= 130f && b >= 85f && r >= b + 15f)
                {
                    SampleHorizontalAverage(basePtr, stride, xStart, xEnd, y - 6, out _, out _, out _, out float lumaUp);
                    SampleHorizontalAverage(basePtr, stride, xStart, xEnd, y + 6, out _, out _, out _, out float lumaDown);

                    if (luma - lumaUp >= 25f && luma - lumaDown >= 25f)
                    {
                        foundLine = true;
                        break;
                    }
                }
            }

            if (foundLine) detectedMidpoints++;
        }

        return detectedMidpoints >= 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SampleHorizontalAverage(
        byte* basePtr,
        int stride,
        int xStart,
        int xEnd,
        int y,
        out float avgR,
        out float avgG,
        out float avgB,
        out float avgLuma)
    {
        byte* row = basePtr + y * stride;
        int sumR = 0, sumG = 0, sumB = 0;
        int count = xEnd - xStart + 1;

        for (int x = xStart; x <= xEnd; x++)
        {
            int offset = x * 4;
            sumB += row[offset];
            sumG += row[offset + 1];
            sumR += row[offset + 2];
        }

        float inv = 1f / count;
        avgR = sumR * inv;
        avgG = sumG * inv;
        avgB = sumB * inv;
        avgLuma = 0.299f * avgR + 0.587f * avgG + 0.114f * avgB;
    }
}
