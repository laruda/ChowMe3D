using System.Runtime.InteropServices;

namespace Chowme.Rendering;

/// <summary>
/// Minimal MP4 (H.264) writer built on Windows Media Foundation. Frames are given as top-down RGBA bytes.
/// No external tools or libraries are needed; the H.264 encoder ships with Windows 10 and 11.
/// Media Foundation interfaces are called through their raw vtables, so there is no COM marshaling layer.
/// </summary>
public sealed class Mp4Writer : IDisposable
{
    private IntPtr _writer;
    private IntPtr _buffer;
    private IntPtr _sample;
    private IntPtr _inputType;
    private IntPtr _outputType;
    private readonly int _width;
    private readonly int _height;
    private readonly uint _streamIndex;
    private readonly long _frameDuration;
    private long _frameIndex;
    private bool _finished;
    private static bool _mfStarted;
    private static readonly object MfLock = new();

    private Mp4Writer(IntPtr writer, uint streamIndex, int width, int height, int fps)
    {
        _writer = writer;
        _streamIndex = streamIndex;
        _width = width;
        _height = height;
        _frameDuration = 10_000_000L / Math.Clamp(fps, 1, 120);
    }

    /// <summary>Creates an MP4 file with one H.264 video stream. Width and height are rounded down to even values.</summary>
    public static Mp4Writer Create(string path, int width, int height, int fps)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("MP4 export uses Windows Media Foundation.");
        width = Math.Clamp(width - width % 2, 2, 4096);
        height = Math.Clamp(height - height % 2, 2, 4096);
        fps = Math.Clamp(fps, 1, 120);
        EnsureStarted();

        IntPtr outputType = IntPtr.Zero, inputType = IntPtr.Zero, writer = IntPtr.Zero, buffer = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            outputType = CreateMediaType();
            inputType = CreateMediaType();

            SetVideoType(outputType, MFVideoFormat_H264, width, height, fps);
            Check(AttributesSetUInt32(outputType, MfMtAvgBitrate, Bitrate(width, height, fps)));
            Check(AttributesSetUInt32(outputType, MfMtInterlaceMode, 2 /* progressive */));
            // Baseline profile plays everywhere, including older phones and web views.
            Check(AttributesSetUInt32(outputType, MfMtMpeg2Profile, 66));

            Check(MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out writer));
            Check(SinkAddStream(writer, outputType, out uint streamIndex));

            // RGB32 (B,G,R,X) is bottom-up by default in Media Foundation; rows are flipped when writing.
            SetVideoType(inputType, MFVideoFormat_RGB32, width, height, fps);
            Check(AttributesSetUInt32(inputType, MfMtDefaultStride, (uint)(-(width * 4))));
            Check(SinkSetInputMediaType(writer, streamIndex, inputType, IntPtr.Zero));
            Check(SinkBeginWriting(writer));

            Check(MFCreateMemoryBuffer((uint)(width * height * 4), out buffer));
            Check(MFCreateSample(out sample));
            Check(SampleAddBuffer(sample, buffer));

            var result = new Mp4Writer(writer, streamIndex, width, height, fps)
            {
                _buffer = buffer, _sample = sample, _inputType = inputType, _outputType = outputType
            };
            writer = buffer = sample = inputType = outputType = IntPtr.Zero; // owned by the result now
            return result;
        }
        finally
        {
            ReleasePtr(sample);
            ReleasePtr(buffer);
            ReleasePtr(writer);
            ReleasePtr(inputType);
            ReleasePtr(outputType);
        }
    }

    /// <summary>Appends one frame: top-down RGBA pixels with the given stride in bytes.</summary>
    public void WriteFrame(byte[] rgba, int stride)
    {
        if (_writer == IntPtr.Zero || _finished) throw new InvalidOperationException("The MP4 writer is closed.");
        if (rgba.Length < stride * _height || stride < _width * 4) throw new ArgumentException("The frame buffer is too small.", nameof(rgba));
        Check(BufferLock(_buffer, out IntPtr dest));
        try
        {
            int rowBytes = _width * 4;
            unsafe
            {
                byte* dstBase = (byte*)dest;
                fixed (byte* srcBase = rgba)
                {
                    for (int y = 0; y < _height; y++)
                    {
                        byte* src = srcBase + (long)y * stride;
                        byte* dst = dstBase + (long)(_height - 1 - y) * rowBytes;
                        for (int x = 0; x < _width; x++)
                        {
                            dst[x * 4 + 0] = src[x * 4 + 2];
                            dst[x * 4 + 1] = src[x * 4 + 1];
                            dst[x * 4 + 2] = src[x * 4 + 0];
                            dst[x * 4 + 3] = 255;
                        }
                    }
                }
            }
        }
        finally
        {
            Check(BufferUnlock(_buffer));
        }
        Check(BufferSetCurrentLength(_buffer, (uint)(_width * _height * 4)));
        long time = _frameIndex * _frameDuration;
        Check(SampleSetSampleTime(_sample, time));
        Check(SampleSetSampleDuration(_sample, _frameDuration));
        Check(SinkWriteSample(_writer, _streamIndex, _sample));
        _frameIndex++;
    }

    /// <summary>Writes the file index and closes the stream. After this call the writer cannot be used.</summary>
    public void Finish()
    {
        if (_writer == IntPtr.Zero || _finished) return;
        _finished = true;
        try
        {
            Check(SinkFinalize(_writer));
        }
        finally
        {
            Release();
        }
    }

    public void Dispose()
    {
        if (!_finished && _writer != IntPtr.Zero)
        {
            try { Finish(); }
            catch { /* best effort on dispose */ }
            return;
        }
        Release();
    }

    private void Release()
    {
        ReleasePtr(_sample);
        ReleasePtr(_buffer);
        ReleasePtr(_writer);
        ReleasePtr(_inputType);
        ReleasePtr(_outputType);
        _sample = _buffer = _writer = _inputType = _outputType = IntPtr.Zero;
    }

    private static uint Bitrate(int width, int height, int fps)
    {
        double bps = (double)width * height * fps * 0.2; // about 2.4 Mbit/s at 640x640 and 30 fps
        return (uint)Math.Clamp(bps, 400_000, 40_000_000);
    }

    private static void EnsureStarted()
    {
        lock (MfLock)
        {
            if (_mfStarted) return;
            int hr = MFStartup(MFVersion, 0);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            _mfStarted = true;
        }
    }

    private static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }


    private static void ReleasePtr(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return;
        unsafe
        {
            // IUnknown::Release is vtable slot 2.
            ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vtbl(ptr)[2])(ptr);
        }
    }

    private static IntPtr CreateMediaType()
    {
        Check(MFCreateMediaType(out IntPtr type));
        return type;
    }

    private static void SetVideoType(IntPtr type, Guid subtype, int width, int height, int fps)
    {
        Check(AttributesSetGuid(type, MfMtMajorType, MFMediaTypeVideo));
        Check(AttributesSetGuid(type, MfMtSubtype, subtype));
        Check(AttributesSetUInt64(type, MfMtFrameSize, ((ulong)(uint)width << 32) | (uint)height));
        Check(AttributesSetUInt64(type, MfMtFrameRate, ((ulong)(uint)fps << 32) | 1));
        Check(AttributesSetUInt64(type, MfMtPixelAspectRatio, ((ulong)1 << 32) | 1));
    }

    // ------------------------------------------------------------------ Raw vtable helpers

    private static unsafe IntPtr* Vtbl(IntPtr obj) => *(IntPtr**)obj;

    // IMFAttributes methods start at slot 3 (after IUnknown): SetUINT32 = 19, SetUINT64 = 20, SetGUID = 22.
    private static unsafe int AttributesSetUInt32(IntPtr attrs, Guid key, uint value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vtbl(attrs)[3 + 18])(attrs, &key, value);

    private static unsafe int AttributesSetUInt64(IntPtr attrs, Guid key, ulong value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Vtbl(attrs)[3 + 19])(attrs, &key, value);

    private static unsafe int AttributesSetGuid(IntPtr attrs, Guid key, Guid value) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vtbl(attrs)[3 + 21])(attrs, &key, &value);

    // IMFMediaBuffer: Lock = 1, Unlock = 2, SetCurrentLength = 4.
    private static unsafe int BufferLock(IntPtr buffer, out IntPtr data)
    {
        IntPtr ptr = IntPtr.Zero;
        uint maxLength = 0, currentLength = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, uint*, uint*, int>)Vtbl(buffer)[3])(buffer, &ptr, &maxLength, &currentLength);
        data = ptr;
        return hr;
    }

    private static unsafe int BufferUnlock(IntPtr buffer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(buffer)[4])(buffer);

    private static unsafe int BufferSetCurrentLength(IntPtr buffer, uint length) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vtbl(buffer)[6])(buffer, length);

    // IMFSample extends IMFAttributes (30 methods): SetSampleTime = 34, SetSampleDuration = 36, AddBuffer = 40.
    private static unsafe int SampleSetSampleTime(IntPtr sample, long time) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vtbl(sample)[3 + 33])(sample, time);

    private static unsafe int SampleSetSampleDuration(IntPtr sample, long duration) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vtbl(sample)[3 + 35])(sample, duration);

    private static unsafe int SampleAddBuffer(IntPtr sample, IntPtr buffer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vtbl(sample)[3 + 39])(sample, buffer);

    // IMFSinkWriter: AddStream = 1, SetInputMediaType = 2, BeginWriting = 3, WriteSample = 4, Finalize = 9.
    private static unsafe int SinkAddStream(IntPtr writer, IntPtr targetType, out uint streamIndex)
    {
        uint index = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Vtbl(writer)[3])(writer, targetType, &index);
        streamIndex = index;
        return hr;
    }

    private static unsafe int SinkSetInputMediaType(IntPtr writer, uint streamIndex, IntPtr inputType, IntPtr parameters) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Vtbl(writer)[4])(writer, streamIndex, inputType, parameters);

    private static unsafe int SinkBeginWriting(IntPtr writer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(writer)[5])(writer);

    private static unsafe int SinkWriteSample(IntPtr writer, uint streamIndex, IntPtr sample) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Vtbl(writer)[6])(writer, streamIndex, sample);

    private static unsafe int SinkFinalize(IntPtr writer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(writer)[3 + 8])(writer);

    // ------------------------------------------------------------------ Media Foundation interop

    private const uint MFVersion = 0x00020070;
    private static readonly Guid MfMtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MfMtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MfMtAvgBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    private static readonly Guid MfMtInterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    private static readonly Guid MfMtFrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid MfMtFrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid MfMtPixelAspectRatio = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    private static readonly Guid MfMtDefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid MfMtMpeg2Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid MFMediaTypeVideo = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_H264 = new("34363248-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFVideoFormat_RGB32 = new("00000016-0000-0010-8000-00aa00389b71");

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMediaType(out IntPtr type);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateSample(out IntPtr sample);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMemoryBuffer(uint maxLength, out IntPtr buffer);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);
}
