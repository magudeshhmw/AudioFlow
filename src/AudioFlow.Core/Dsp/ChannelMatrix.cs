namespace AudioFlow.Core.Dsp;

/// <summary>
/// Mixing matrix from a source channel layout to a destination layout, derived from WAVEFORMATEXTENSIBLE masks.
/// Coefficients follow common ITU-style downmix practice (centre/surround at -3 dB, LFE dropped on downmix).
/// </summary>
public sealed class ChannelMatrix
{
    // Speaker bits (ksmedia.h)
    public const uint FL = 0x1, FR = 0x2, FC = 0x4, LFE = 0x8, BL = 0x10, BR = 0x20, FLC = 0x40, FRC = 0x80,
        BC = 0x100, SL = 0x200, SR = 0x400;

    private const float M3dB = 0.70710677f;

    public int SourceChannels { get; }
    public int DestinationChannels { get; }
    /// <summary>[dst, src]</summary>
    public float[,] Coefficients { get; }
    public bool IsIdentity { get; }

    public ChannelMatrix(int srcChannels, uint srcMask, int dstChannels, uint dstMask)
    {
        SourceChannels = srcChannels;
        DestinationChannels = dstChannels;
        Coefficients = new float[dstChannels, srcChannels];
        var src = Positions(srcChannels, srcMask);
        var dst = Positions(dstChannels, dstMask);

        if (srcChannels == dstChannels && src.SequenceEqual(dst))
        {
            for (int i = 0; i < srcChannels; i++) Coefficients[i, i] = 1f;
            IsIdentity = true;
            return;
        }

        // Mono source: feed it to front L/R (or centre if dst is mono / has no L/R).
        if (srcChannels == 1)
        {
            int l = Array.IndexOf(dst, FL), r = Array.IndexOf(dst, FR), c = Array.IndexOf(dst, FC);
            if (l >= 0 && r >= 0) { Coefficients[l, 0] = 1f; Coefficients[r, 0] = 1f; }
            else if (c >= 0) Coefficients[c, 0] = 1f;
            else Coefficients[0, 0] = 1f;
            return;
        }

        // Mono destination: average front pair (+ others at -3 dB).
        if (dstChannels == 1)
        {
            for (int s = 0; s < srcChannels; s++)
            {
                uint p = src[s];
                Coefficients[0, s] = p switch
                {
                    FL or FR => 0.5f,
                    FC => M3dB,
                    LFE => 0f,
                    _ => 0.5f * M3dB
                };
            }
            return;
        }

        for (int s = 0; s < srcChannels; s++)
        {
            uint p = src[s];
            int direct = Array.IndexOf(dst, p);
            if (direct >= 0) { Coefficients[direct, s] = 1f; continue; }
            // Fold missing speakers into what the destination has.
            int dl = Array.IndexOf(dst, FL), dr = Array.IndexOf(dst, FR);
            switch (p)
            {
                case FC or BC when dl >= 0 && dr >= 0:
                    Coefficients[dl, s] += M3dB; Coefficients[dr, s] += M3dB; break;
                case BL or SL or FLC when dl >= 0:
                    int altL = Array.IndexOf(dst, p == BL ? SL : p == SL ? BL : FL);
                    if (altL >= 0 && p != FLC) Coefficients[altL, s] += 1f; else Coefficients[dl, s] += M3dB; break;
                case BR or SR or FRC when dr >= 0:
                    int altR = Array.IndexOf(dst, p == BR ? SR : p == SR ? BR : FR);
                    if (altR >= 0 && p != FRC) Coefficients[altR, s] += 1f; else Coefficients[dr, s] += M3dB; break;
                case LFE: break; // dropped when destination has no LFE
                default:
                    if (s < dstChannels) Coefficients[s, s] += 1f; break; // unknown layout: pass through by index
            }
        }

        // Prevent clipping when several sources fold into one destination: normalise rows whose sum exceeds ~1.7.
        for (int d = 0; d < dstChannels; d++)
        {
            float sum = 0; for (int s = 0; s < srcChannels; s++) sum += Coefficients[d, s];
            if (sum > 1.7f) for (int s = 0; s < srcChannels; s++) Coefficients[d, s] /= sum / 1.7f;
        }
    }

    /// <summary>Speaker bit for each channel index; unknown channels get 0x80000000+index.</summary>
    /// <summary>
    /// Weights that fold a source frame into the one signal a device plays in a Left / Right / Center role
    /// (null for Stereo). Left takes the left-side channels (centre and surrounds at −3 dB), Right mirrors
    /// it, Center averages left and right. LFE is left out.
    /// </summary>
    public static float[]? RoleWeights(Engine.ChannelRole role, int srcChannels, uint srcMask)
    {
        if (role == Engine.ChannelRole.Stereo) return null;
        var pos = Positions(srcChannels, srcMask);
        var w = new float[srcChannels];
        if (srcChannels == 1) { w[0] = 1f; return w; }
        for (int i = 0; i < srcChannels; i++)
        {
            uint p = pos[i];
            bool left = p is FL or FLC or BL or SL, right = p is FR or FRC or BR or SR, front = p is FL or FR or FLC or FRC;
            w[i] = role switch
            {
                Engine.ChannelRole.Left => left ? (front ? 1f : M3dB) : p == FC ? M3dB : 0f,
                Engine.ChannelRole.Right => right ? (front ? 1f : M3dB) : p == FC ? M3dB : 0f,
                _ => p == FC ? M3dB : (left || right) ? (front ? 0.5f : 0.5f * M3dB) : 0f,
            };
        }
        return w;
    }

    internal static uint[] Positions(int channels, uint mask)
    {
        var result = new uint[channels];
        int i = 0;
        for (int bit = 0; bit < 18 && i < channels; bit++)
            if ((mask & (1u << bit)) != 0) result[i++] = 1u << bit;
        if (i < channels)
        {
            // Mask missing or incomplete: assume the standard order for common counts.
            var fallback = channels switch
            {
                1 => new[] { FC },
                2 => new[] { FL, FR },
                4 => new[] { FL, FR, BL, BR },
                6 => new[] { FL, FR, FC, LFE, BL, BR },
                8 => new[] { FL, FR, FC, LFE, BL, BR, SL, SR },
                _ => null
            };
            if (fallback != null && i == 0) return fallback;
            for (; i < channels; i++) result[i] = 0x80000000u + (uint)i;
        }
        return result;
    }

    /// <summary>Applies the matrix to one frame.</summary>
    public void Apply(ReadOnlySpan<float> src, Span<float> dst)
    {
        if (IsIdentity) { src.CopyTo(dst); return; }
        for (int d = 0; d < DestinationChannels; d++)
        {
            float acc = 0;
            for (int s = 0; s < SourceChannels; s++) acc += Coefficients[d, s] * src[s];
            dst[d] = acc;
        }
    }
}
