using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Syno.TinyTorrent.Controls;
using Windows.Foundation;

namespace Syno.TinyTorrent.Torrents;

/// <summary>
/// The bitmaps of one picture of the map, with the sprites drawn over it.
/// Rate-only completions share frozen pixels. A picture returns to the
/// worker after its cached, pending and shown references have retired.
/// </summary>
internal sealed class MapPicture : IDisposable
{
    private readonly Sprites _sprites;
    private int _references = 1;
    internal CanvasDevice Device => _sprites.Device;
    internal float Dpi => _sprites.Dpi;

    internal MapPicture(Sprites sprites, MapView view)
    {
        _sprites = sprites;
        sprites.Retain();
        Size = view.Size;
        try
        {
            Bitmap = new(sprites.Device, (float)view.Size.Width, (float)view.Size.Height, sprites.Dpi);
            Arcs = new(sprites.Device, (float)view.Size.Width, (float)view.Size.Height, sprites.Dpi);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The size in DIPs it was made for, which its pixels round.</summary>
    internal Size Size { get; }

    internal CanvasRenderTarget Bitmap { get; }
    internal CanvasRenderTarget Arcs { get; }
    internal CanvasRenderTarget Mark => _sprites.Mark;
    internal CanvasRenderTarget Dot => _sprites.Dot;
    internal CanvasRenderTarget Halo => _sprites.Halo;
    internal void Retain() => Interlocked.Increment(ref _references);

    /// <returns>Whether this was the last reference, so the picture can be drawn into again.</returns>
    internal bool Release() => Interlocked.Decrement(ref _references) == 0;

    public void Dispose()
    {
        Bitmap?.Dispose();
        Arcs?.Dispose();
        _sprites.Release();
    }

    /// <summary>
    /// The dot, mark and halo sprites for one device and DPI. Every picture of
    /// that device and DPI draws the same pixels, so they share one set. The
    /// render worker owns the current set and each picture holds a reference,
    /// because the game loop draws with the sprites of the picture it shows
    /// after the worker has moved on to another device or DPI. The last
    /// reference disposes the set, and every picture is disposed on the worker.
    /// </summary>
    internal sealed class Sprites
    {
        internal const float MarkerRadius = 1.5f;
        internal const float HaloRadius = 4;

        /// <summary>The centre of the dot's head in its mark.</summary>
        internal static readonly Vector2 Head = new(9, 4);

        private int _references = 1;

        internal Sprites(CanvasDevice device, float dpi)
        {
            Device = device;
            Dpi = dpi;
            try
            {
                Mark = new(device, 13, 8, dpi);
                DrawMark(Mark, device);
                Dot = new(device, 2 * (MarkerRadius + 1), 2 * (MarkerRadius + 1), dpi);
                DrawDot(Dot);
                Halo = new(device, 2 * (HaloRadius + 1), 2 * (HaloRadius + 1), dpi);
                DrawHalo(Halo, device);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal CanvasDevice Device { get; }
        internal float Dpi { get; }
        internal CanvasRenderTarget Mark { get; }
        internal CanvasRenderTarget Dot { get; }
        internal CanvasRenderTarget Halo { get; }

        internal void Retain() => Interlocked.Increment(ref _references);

        internal void Release()
        {
            if (Interlocked.Decrement(ref _references) == 0)
            {
                Dispose();
            }
        }

        private void Dispose()
        {
            Mark?.Dispose();
            Dot?.Dispose();
            Halo?.Dispose();
        }

        private static void DrawDot(CanvasRenderTarget dot)
        {
            const float radius = MarkerRadius;
            using var session = dot.CreateDrawingSession();
            session.Clear(Microsoft.UI.Colors.Transparent);
            session.FillCircle(radius + 1, radius + 1, radius, Microsoft.UI.Colors.White);
        }

        private static void DrawHalo(CanvasRenderTarget halo, CanvasDevice device)
        {
            var centre = new Vector2(HaloRadius + 1);
            var white = Microsoft.UI.Colors.White;
            using var session = halo.CreateDrawingSession();
            session.Clear(Microsoft.UI.Colors.Transparent);
            using var brush = new CanvasRadialGradientBrush(device,
                [
                    new CanvasGradientStop { Position = 0, Color = Colour.Alpha(white, .3) },
                    new CanvasGradientStop { Position = .4f, Color = Colour.Alpha(white, .12) },
                    new CanvasGradientStop { Position = 1, Color = Colour.Alpha(white, 0) },
                ])
            {
                Center = centre,
                RadiusX = HaloRadius,
                RadiusY = HaloRadius,
            };
            session.FillCircle(centre, HaloRadius, brush);
            session.FillCircle(centre, MarkerRadius, white);
        }

        // A dot is this white mark pointing along +X: a 4.5-DIP round head with a
        // soft glow out to 7 DIPs across, and a tail that tapers and fades out 8
        // DIPs behind it. Dots of one direction on a route sit at least 15 DIPs
        // apart, so a longer tail would join them into a line. The mark is made
        // again on a new device or DPI.
        private static void DrawMark(CanvasRenderTarget mark, CanvasDevice device)
        {
            var white = Microsoft.UI.Colors.White;
            using var session = mark.CreateDrawingSession();
            session.Clear(Microsoft.UI.Colors.Transparent);
            using var tail = new CanvasLinearGradientBrush(device, Colour.Alpha(white, .6), Colour.Alpha(white, 0))
            {
                StartPoint = Head,
                EndPoint = Head with { X = Head.X - 8 },
            };
            using var shape = CanvasGeometry.CreatePolygon(
                device,
                [
                    Head with { Y = Head.Y - 1.2f },
                    Head with { Y = Head.Y + 1.2f },
                    Head with { X = Head.X - 8 },
                ]
            );
            session.FillGeometry(shape, tail);
            using var head = new CanvasRadialGradientBrush(
                device,
                [
                    new CanvasGradientStop { Position = 0, Color = white },
                    new CanvasGradientStop { Position = 1.75f / 3.5f, Color = white },
                    new CanvasGradientStop { Position = 2.25f / 3.5f, Color = Colour.Alpha(white, .45) },
                    new CanvasGradientStop { Position = 1, Color = Colour.Alpha(white, 0) },
                ]
            )
            {
                Center = Head,
                RadiusX = 3.5f,
                RadiusY = 3.5f,
            };
            session.FillCircle(Head, 3.5f, head);
        }
    }
}
