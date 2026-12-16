using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace AutoBotJazzRoblox.Core;

public sealed unsafe class FeedbackReader
{
    private const int TplW = 8;
    private const int TplH = 12;
    private const int TplLen = TplW * TplH;

    private static readonly char[] TemplateChars = ['0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '+', 'm', 's'];
    private static readonly float[][] Templates = BuildTemplates();

    private byte[] _mask = [];
    private int[] _colCounts = [];

    public static Rectangle GetFeedbackBounds(BotConfig config)
    {
        if (config.Lanes.Length < 4)
        {
            return new Rectangle(350, 520, 280, 40);
        }

        float spacing = config.GetAverageLaneSpacing();
        int centerX = (config.Lanes[1].X + config.Lanes[2].X) / 2;
        int avgHitY = (config.Lanes[1].Y + config.Lanes[2].Y) / 2;

        int width = Math.Clamp((int)MathF.Round(spacing * 3.0f), 220, 420);
        int height = Math.Clamp((int)MathF.Round(spacing * 0.44f), 30, 56);
        int x = Math.Max(0, centerX - width / 2);
        int y = Math.Max(0, avgHitY + Math.Clamp((int)MathF.Round(spacing * 0.16f), 12, 32));

        return new Rectangle(x, y, width, height);
    }

    public bool TryParseFeedback(byte* basePtr, int stride, int width, int height, out double errorMs)
    {
        errorMs = 0;
        if (width < 20 || height < 10) return false;

        int totalPixels = width * height;
        if (_mask.Length < totalPixels)
        {
            _mask = new byte[totalPixels];
        }
        if (_colCounts.Length < width)
        {
            _colCounts = new int[width];
        }

        Array.Clear(_colCounts, 0, width);

        // Binarize bright neutral text pixels
        for (int y = 0; y < height; y++)
        {
            byte* row = basePtr + y * stride;
            int rowIdx = y * width;
            for (int x = 0; x < width; x++)
            {
                int off = x * 4;
                byte b = row[off];
                byte g = row[off + 1];
                byte r = row[off + 2];

                int max = r > g ? (r > b ? r : b) : (g > b ? g : b);
                int min = r < g ? (r < b ? r : b) : (g < b ? g : b);

                if (min >= 145 && (max - min) <= 65)
                {
                    _mask[rowIdx + x] = 1;
                    _colCounts[x]++;
                }
                else
                {
                    _mask[rowIdx + x] = 0;
                }
            }
        }

        // Segment horizontal runs of foreground columns
        Span<int> segX0 = stackalloc int[64];
        Span<int> segX1 = stackalloc int[64];
        int segCount = 0;

        int xCursor = 0;
        while (xCursor < width && segCount < 64)
        {
            if (_colCounts[xCursor] == 0)
            {
                xCursor++;
                continue;
            }

            int start = xCursor;
            while (xCursor < width && _colCounts[xCursor] > 0) xCursor++;
            int end = xCursor - 1;

            segX0[segCount] = start;
            segX1[segCount] = end;
            segCount++;
        }

        if (segCount < 3) return false;

        // Compute dominant text band height from taller segments
        int maxSegH = 0;
        for (int i = 0; i < segCount; i++)
        {
            GetSegmentYBounds(segX0[i], segX1[i], width, height, out int y0, out int y1);
            int h = y1 - y0 + 1;
            if (h > maxSegH && h <= height - 2) maxSegH = h;
        }
        if (maxSegH < 6) return false;

        Span<char> chars = stackalloc char[64];
        Span<float> confs = stackalloc float[64];
        int charCount = 0;
        float[] glyphBuf = new float[TplLen];

        for (int i = 0; i < segCount && charCount < 64; i++)
        {
            int x0 = segX0[i];
            int x1 = segX1[i];
            GetSegmentYBounds(x0, x1, width, height, out int y0, out int y1);
            int w = x1 - x0 + 1;
            int h = y1 - y0 + 1;

            if (w < 1 || h < 1) continue;

            // Detect minus sign: short and horizontal
            if (h <= Math.Max(4, (int)(maxSegH * 0.40f)) && w >= Math.Max(3, h))
            {
                chars[charCount] = '-';
                confs[charCount] = 0.85f;
                charCount++;
                continue;
            }

            if (h < Math.Max(5, (int)(maxSegH * 0.50f)))
            {
                continue;
            }

            ResampleSegmentToTemplate(x0, y0, x1, y1, width, glyphBuf);
            char bestChar = MatchTemplate(glyphBuf, out float bestScore);
            if (bestScore >= 0.52f)
            {
                chars[charCount] = bestChar;
                confs[charCount] = bestScore;
                charCount++;
            }
        }

        return TryExtractSignedMilliseconds(chars[..charCount], out errorMs);
    }

    private static bool TryExtractSignedMilliseconds(ReadOnlySpan<char> tokens, out double errorMs)
    {
        errorMs = 0;
        if (tokens.Length < 4) return false;

        // Look for [sign][1..3 digits]['m']['s']
        for (int i = 0; i <= tokens.Length - 4; i++)
        {
            char sign = tokens[i];
            if (sign != '-' && sign != '+') continue;

            int j = i + 1;
            int val = 0;
            int digits = 0;
            while (j < tokens.Length && char.IsDigit(tokens[j]) && digits < 3)
            {
                val = val * 10 + (tokens[j] - '0');
                digits++;
                j++;
            }

            if (digits == 0) continue;

            bool hasMs = j + 1 < tokens.Length && tokens[j] == 'm' && tokens[j + 1] == 's';
            if (!hasMs) continue;

            if (val > 180) continue;
            errorMs = sign == '-' ? -val : val;
            return true;
        }

        return false;
    }

    private void GetSegmentYBounds(int x0, int x1, int width, int height, out int y0, out int y1)
    {
        y0 = height - 1;
        y1 = 0;
        for (int y = 0; y < height; y++)
        {
            int rowIdx = y * width;
            for (int x = x0; x <= x1; x++)
            {
                if (_mask[rowIdx + x] != 0)
                {
                    if (y < y0) y0 = y;
                    if (y > y1) y1 = y;
                    break;
                }
            }
        }
    }

    private void ResampleSegmentToTemplate(int x0, int y0, int x1, int y1, int width, float[] dst)
    {
        int sw = x1 - x0 + 1;
        int sh = y1 - y0 + 1;

        for (int ty = 0; ty < TplH; ty++)
        {
            int sy0 = y0 + (ty * sh) / TplH;
            int sy1 = y0 + Math.Max(sy0 - y0, ((ty + 1) * sh - 1) / TplH);
            for (int tx = 0; tx < TplW; tx++)
            {
                int sx0 = x0 + (tx * sw) / TplW;
                int sx1 = x0 + Math.Max(sx0 - x0, ((tx + 1) * sw - 1) / TplW);

                int sum = 0;
                int cnt = 0;
                for (int sy = sy0; sy <= sy1; sy++)
                {
                    int rowIdx = sy * width;
                    for (int sx = sx0; sx <= sx1; sx++)
                    {
                        sum += _mask[rowIdx + sx];
                        cnt++;
                    }
                }
                dst[ty * TplW + tx] = cnt > 0 ? (float)sum / cnt : 0f;
            }
        }
    }

    private static char MatchTemplate(float[] glyph, out float bestScore)
    {
        bestScore = -1f;
        char best = '?';

        for (int t = 0; t < Templates.Length; t++)
        {
            float[] tpl = Templates[t];
            float dot = 0f;
            float nA = 0f;
            float nB = 0f;
            for (int i = 0; i < TplLen; i++)
            {
                float a = glyph[i];
                float b = tpl[i];
                dot += a * b;
                nA += a * a;
                nB += b * b;
            }

            float denom = MathF.Sqrt(nA * nB);
            float score = denom > 1e-5f ? dot / denom : 0f;
            if (score > bestScore)
            {
                bestScore = score;
                best = TemplateChars[t];
            }
        }

        return best;
    }

    private static float[][] BuildTemplates()
    {
        var result = new float[TemplateChars.Length][];
        using var font = new Font("Segoe UI", 22f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var bmp = new Bitmap(48, 48, PixelFormat.Format32bppArgb);

        for (int cIdx = 0; cIdx < TemplateChars.Length; cIdx++)
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawString(TemplateChars[cIdx].ToString(), font, Brushes.White, 4, 4);
            }

            int x0 = 47, y0 = 47, x1 = 0, y1 = 0;
            for (int y = 0; y < 48; y++)
            {
                for (int x = 0; x < 48; x++)
                {
                    if (bmp.GetPixel(x, y).R >= 100)
                    {
                        if (x < x0) x0 = x;
                        if (x > x1) x1 = x;
                        if (y < y0) y0 = y;
                        if (y > y1) y1 = y;
                    }
                }
            }

            var tpl = new float[TplLen];
            int sw = Math.Max(1, x1 - x0 + 1);
            int sh = Math.Max(1, y1 - y0 + 1);

            for (int ty = 0; ty < TplH; ty++)
            {
                int sy0 = y0 + (ty * sh) / TplH;
                int sy1 = y0 + Math.Max(sy0 - y0, ((ty + 1) * sh - 1) / TplH);
                for (int tx = 0; tx < TplW; tx++)
                {
                    int sx0 = x0 + (tx * sw) / TplW;
                    int sx1 = x0 + Math.Max(sx0 - x0, ((tx + 1) * sw - 1) / TplW);

                    float sum = 0f;
                    int cnt = 0;
                    for (int sy = sy0; sy <= sy1; sy++)
                    {
                        for (int sx = sx0; sx <= sx1; sx++)
                        {
                            sum += bmp.GetPixel(sx, sy).R / 255f;
                            cnt++;
                        }
                    }
                    tpl[ty * TplW + tx] = cnt > 0 ? sum / cnt : 0f;
                }
            }

            result[cIdx] = tpl;
        }

        return result;
    }
}
