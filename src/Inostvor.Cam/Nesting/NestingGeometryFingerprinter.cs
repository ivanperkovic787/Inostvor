using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Geometry;
using Inostvor.Kernel.Primitives;

namespace Inostvor.Cam.Nesting;

/// <summary>
/// N5.4 §0: otisak vanjske konture koja ulazi u nesting.
///
/// <para><b>Hashira se sama kontura, ne izvor dijela.</b> Tako otisak ne mora znati kako je geometrija
/// nastala (DXF, oblik, nul-točka) — pokriva točno ono što ide u tessellaciju. Ako se kontura razlikuje
/// i u jednom bitu, otisak je drugi; u najgorem slučaju to je dodatni promašaj keša, nikad pogrešan
/// NFP.</para>
///
/// <para><b>Nerotirani okvir.</b> Rotacija je zasebno polje <see cref="NestingGeometryKey"/>, pa se
/// otisak uzima PRIJE rotacije — inače bi ista geometrija pod dva kuta dala dva otiska i kut bi se
/// brojao dvaput.</para>
///
/// <para>Vrijednosti su bitovni zapis <c>double</c>-a (little-endian), ne tekst: cjevovod je
/// deterministički, pa isti ulaz daje iste bitove, a tekstualno zaokruživanje moglo bi spojiti dvije
/// različite konture.</para>
/// </summary>
internal static class NestingGeometryFingerprinter
{
    /// <summary>Verzija formata — mijenja se ako se promijeni ŠTO ulazi u otisak.</summary>
    private const string FormatVersion = "inostvor.nesting.geometry.v1";

    private const byte LineTag = 1;
    private const byte ArcTag = 2;
    private const byte OtherTag = 3;

    public static NestingGeometryFingerprint Of(Contour outer)
    {
        ArgumentNullException.ThrowIfNull(outer);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(FormatVersion));

        Span<byte> buffer = stackalloc byte[8];
        foreach (var segment in outer.Polyline)
        {
            switch (segment)
            {
                case LineSeg line:
                    hash.AppendData([LineTag]);
                    Append(hash, buffer, line.StartPoint);
                    Append(hash, buffer, line.EndPoint);
                    break;

                case ArcSeg arc:
                    // Pravo stanje luka (središte, polumjer, početni kut, predznačeni opseg), ne
                    // krajnje točke: puni krug ima isti početak i kraj, a razlikuje ga tek opseg.
                    hash.AppendData([ArcTag]);
                    Append(hash, buffer, arc.Center);
                    Append(hash, buffer, arc.Radius);
                    Append(hash, buffer, arc.StartAngle);
                    Append(hash, buffer, arc.SweepAngle);
                    break;

                default:
                    // Nepoznat segment: tip + krajevi. Tessellacija ga danas čita samo po početnoj
                    // točki, pa ovo pokriva sve što ulazi u obris.
                    hash.AppendData([OtherTag]);
                    hash.AppendData(Encoding.UTF8.GetBytes(segment.GetType().FullName ?? segment.GetType().Name));
                    Append(hash, buffer, segment.StartPoint);
                    Append(hash, buffer, segment.EndPoint);
                    break;
            }
        }

        var value = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        return new NestingGeometryFingerprint(value);
    }

    private static void Append(IncrementalHash hash, Span<byte> buffer, Point2 point)
    {
        Append(hash, buffer, point.X);
        Append(hash, buffer, point.Y);
    }

    private static void Append(IncrementalHash hash, Span<byte> buffer, double value)
    {
        BinaryPrimitives.WriteDoubleLittleEndian(buffer, value);
        hash.AppendData(buffer);
    }
}
