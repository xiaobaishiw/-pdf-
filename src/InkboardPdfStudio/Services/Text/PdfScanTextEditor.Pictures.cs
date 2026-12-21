using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

// Only the current image instruction receives the replacement. The original
// XObject can still be shared by other pages. Cropping is not redaction.
internal sealed record PicturePixels(byte[] Png, BitmapSource Preview, string Action, Guid Identity,
    bool PreserveSourceColor);

internal static partial class PdfScanTextEditor
{
    internal static iText.Kernel.Pdf.Xobject.PdfImageXObject BuildPicture(
        PdfPage page, string name, PicturePixels pixels)
    {
        var data = iText.IO.Image.ImageDataFactory.Create(pixels.Png);
        var output = new iText.Kernel.Pdf.Xobject.PdfImageXObject(data);
        if (!pixels.PreserveSourceColor) return output;

        // WPF's PNG encoder can insert a gAMA chunk. Interpreting it as
        // a new CalRGB space changes the appearance even though no sample
        // values changed. Geometric transforms retain the source description.
        // A replacement file starts its own color history.
        if (page.GetResources().GetResourceObject(PdfName.XObject, new PdfName(name)) is not PdfStream original)
            throw PdfContentProgram.Unsafe();
        var result = output.GetPdfObject();
        static int Components(PdfObject value)
        {
            var model = value is PdfArray array ? array.GetAsName(0) : value as PdfName;
            if (PdfName.DeviceRGB.Equals(model) || PdfName.CalRGB.Equals(model)) return 3;
            if (PdfName.DeviceGray.Equals(model) || PdfName.CalGray.Equals(model)) return 1;
            if (PdfName.ICCBased.Equals(model) && value is PdfArray icc)
                return icc.GetAsStream(1)?.GetAsNumber(PdfName.N)?.IntValue() ?? 0;
            return 0;
        }
        var sourceSpace = original.Get(PdfName.ColorSpace);
        int channels = Components(sourceSpace);
        if (channels is not (1 or 3) || channels != Components(result.Get(PdfName.ColorSpace)))
            throw new InvalidDataException("无法保留原图的色彩空间，已取消图片修改。");
        result.Put(PdfName.ColorSpace, original.Get(PdfName.ColorSpace, false));
        foreach (var key in new[] { new PdfName("Intent"), new PdfName("Interpolate") })
        {
            if (original.ContainsKey(key)) result.Put(key, original.Get(key,false));
            else result.Remove(key);
        }
        return output;
    }

    internal static (PicturePixels Pixels,Rect Bounds) PreparePicture(byte[] source,NativeImagePlacement image,
        Rect frame, string command, Rect? crop, string? path)
    {
        using var pdf=new PdfDocument(PdfReaders.Open(source));
        var page=pdf.GetPage(image.Page);
        var space=PageCoordinates.FromPage(page);
        var analysis=PdfPageAnalysis.Read(page,default);
        var program=PdfContentProgram.Read(page,default,analysis);
        var instance=analysis.Images.SingleOrDefault(i=>i.Operator==image.Operator);
        if(instance is not {CanMove:true} || image.Fingerprint!=program.Fingerprint ||
            !program.CanMove(image.Operator,instance.Name) || image.Original!=instance.Quad.Bounds)
            throw PdfContentProgram.Unsafe();
        if(command=="replace")
        {
            if(path==null || new FileInfo(path).Length is < 8 or > 48*1024*1024)
                throw new InvalidDataException("请选择 48 MB 以内的本地 PNG 或 JPEG 图片。");
            var bytes=File.ReadAllBytes(path);
            var replacement=Load(bytes,true);
            double scale=Math.Min(frame.Width/replacement.PixelWidth,frame.Height/replacement.PixelHeight);
            var bounds=Centered(replacement.PixelWidth*scale,replacement.PixelHeight*scale);
            return Encode(replacement,bounds,"替换图片");
        }

        BitmapSource current;
        if(image.Replacement is { } saved)current=Load(saved.Png,false);
        else
        {
            var original=Decode(page,instance.Name);
            if(original.Stream.ContainsKey(PdfName.SMask) && original.Stream.GetAsStream(PdfName.SMask)
                .GetBytes().Any(b=>b!=255))throw new InvalidDataException("图片包含透明蒙版，已保留原图。");
            current=BitmapSource.Create(original.Width,original.Height,96,96,
                original.Channels==1 ? PixelFormats.Gray8:PixelFormats.Rgb24,
                null,original.Data,original.Width*original.Channels);
            current.Freeze();
        }
        if(command=="crop")
        {
            if(crop is not { } cut || cut.Width<=0 || cut.Height<=0 ||
                cut.X<0 || cut.Y<0 || cut.Right>1.0000001 || cut.Bottom>1.0000001 || cut==new Rect(0,0,1,1))
                throw new InvalidDataException("请先调整要保留的范围。");
            double w=current.PixelWidth,h=current.PixelHeight;
            var left=(int)Math.Round(cut.Left*w);
            var top=(int)Math.Round(cut.Top*h);
            var width=(int)Math.Round(cut.Right*w)-left;
            var height=(int)Math.Round(cut.Bottom*h)-top;
            if(width<1 || height<1 || width==w && height==h)throw new InvalidDataException("裁剪范围不足一个像素。");
            var result=new CroppedBitmap(current,new(left,top,width,height));
            return Encode(result,new Rect(frame.X+frame.Width*left/w,frame.Y+frame.Height*top/h,
                frame.Width*width/w,frame.Height*height/h),"裁剪图片");
        }
        Transform operation=command switch
        {
            "cw"=>new RotateTransform(90),
            "ccw"=>new RotateTransform(-90),
            "flipH"=>new ScaleTransform(-1,1),
            "flipV"=>new ScaleTransform(1,-1),
            _=>throw new InvalidDataException("图片操作不可用。")
        };
        var rotated=new TransformedBitmap(current,operation);
        if(command is "flipH" or "flipV")return Encode(rotated,frame,"翻转图片");
        var factor=Math.Min(1,Math.Min(space.Size.Width/frame.Height,space.Size.Height/frame.Width));
        return Encode(rotated,Centered(frame.Height*factor,frame.Width*factor),"旋转图片");

        Rect Centered(double w,double h)=>new(
            Math.Clamp(frame.X+(frame.Width-w)*.5,0,Math.Max(0,space.Size.Width-w)),
            Math.Clamp(frame.Y+(frame.Height-h)*.5,0,Math.Max(0,space.Size.Height-h)),w,h);

        static BitmapSource Load(byte[] bytes,bool external)
        {
            using var codec=SKCodec.Create(new SKMemoryStream(bytes));
            if(codec==null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg)
                || codec.Info.Width<1 || codec.Info.Height<1 || (long)codec.Info.Width*codec.Info.Height>18_000_000)
                throw new InvalidDataException("仅支持不超过 1800 万像素的 PNG 和 JPEG 图片。");
            using var data=new MemoryStream(bytes,false);
            var decoder=BitmapDecoder.Create(data,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            if(decoder.Frames.Count!=1) throw new InvalidDataException("请选择单帧图片。");
            BitmapSource output=decoder.Frames[0];
            if(external && codec.EncodedOrigin!=SKEncodedOrigin.TopLeft)
            {
                var transform=new TransformGroup();
                var origin=codec.EncodedOrigin;
                // EXIF orientations 2, 4, 5 and 7 are mirrored.
                if((int)origin is 2 or 4 or 5 or 7)transform.Children.Add(new ScaleTransform(-1,1));
                var angle=(int)origin switch {3 or 4=>180,5 or 8=>270,6 or 7=>90,_=>0};
                if(angle!=0)transform.Children.Add(new RotateTransform(angle));
                output=new TransformedBitmap(output,transform);
            }
            output.Freeze();
            return output;
        }

        (PicturePixels,Rect) Encode(BitmapSource pixels,Rect bounds,string verb)
        {
            if(bounds.Width<1 || bounds.Height<1 || !space.Bounds.Contains(bounds))
                throw new InvalidDataException("调整后的图片过小或超出页面。");
            if(pixels.Format!=PixelFormats.Bgra32 && pixels.Format!=PixelFormats.Rgb24 && pixels.Format!=PixelFormats.Gray8)
                pixels=new FormatConvertedBitmap(pixels,PixelFormats.Bgra32,null,0);
            var encoder=new PngBitmapEncoder();
            // A fresh pixel buffer avoids carrying an unrelated photo thumbnail
            // or EXIF data to the new PDF resource.
            var stride=(pixels.PixelWidth*pixels.Format.BitsPerPixel+7)/8;
            var buffer=new byte[stride*pixels.PixelHeight];
            pixels.CopyPixels(buffer,stride,0);
            pixels=BitmapSource.Create(pixels.PixelWidth,pixels.PixelHeight,96,96,pixels.Format,null,buffer,stride);
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using var data=new MemoryStream();
            encoder.Save(data);
            if(data.Length>32L*1024*1024)throw new InvalidDataException("图片处理后超过 32 MB，请先缩小图片。");
            var png=data.ToArray();
            data.Position=0;
            var preview=new BitmapImage();
            preview.BeginInit();
            preview.StreamSource=data;
            preview.CacheOption=BitmapCacheOption.OnLoad;
            if(pixels.PixelWidth>=pixels.PixelHeight && pixels.PixelWidth>1500)preview.DecodePixelWidth=1500;
            else if(pixels.PixelHeight>1500)preview.DecodePixelHeight=1500;
            preview.EndInit();preview.Freeze();
            var preserve = command != "replace" && (image.Replacement?.PreserveSourceColor ?? true);
            return (new(png,preview,verb,Guid.NewGuid(),preserve),bounds);
        }
    }
}
