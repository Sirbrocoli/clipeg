// Words in a picture, for «Search the line»: Windows' own text recognition (Windows.Media.Ocr), in the
// languages of the Windows user's profile. Nothing leaves the PC.
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace CliPeg
{
    static class Ocr
    {
        static readonly SemaphoreSlim one = new SemaphoreSlim(1);
        static bool noEngineLogged;

        public static void Read(Item item, Dispatcher ui)
        {
            if (item == null || !item.IsImage || item.Ocr != null) return;
            var path = item.Path;
            Task.Run(async () =>
            {
                await one.WaitAsync();
                try
                {
                    var text = await Recognize(path);
                    if (text != null) await ui.BeginInvoke((Action)(() => { if (item.Path == path) { item.Ocr = text; Line.Save(); } }));
                }
                catch (Exception e) { Log.Write("ocr", e.Message); }
                finally { one.Release(); }
            });
        }

        static async Task<string> Recognize(string path)
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            // No language pack for reading text: nothing is kept, so it is read once one is added.
            if (engine == null) { if (!noEngineLogged) Log.Write("ocr", "no OCR language installed"); noEngineLogged = true; return null; }
            var file = await StorageFile.GetFileFromPathAsync(path);
            using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read))
            {
                var decoder = await BitmapDecoder.CreateAsync(stream);
                uint max = OcrEngine.MaxImageDimension;
                var transform = new BitmapTransform();
                uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
                if (w > max || h > max)
                {
                    double k = Math.Min((double)max / w, (double)max / h);
                    transform.ScaledWidth = (uint)(w * k); transform.ScaledHeight = (uint)(h * k);
                }
                using (var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                                                                       ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage))
                {
                    var result = await engine.RecognizeAsync(bitmap);
                    return result.Text ?? "";
                }
            }
        }
    }
}
