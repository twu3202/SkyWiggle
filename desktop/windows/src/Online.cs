using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
namespace Wiggle {
// x64 only. Fields follow the pinned sherpa-onnx C ABI. No system installation.
internal sealed class Online : IDisposable {
    const string VersionExpected="1.12.20";
    const int BaseOffset=144;
    [StructLayout(LayoutKind.Explicit,Size=BaseOffset+128)]
    struct Config {
        [FieldOffset(0)]public int Rate;
        [FieldOffset(4)]public int Features;
        [FieldOffset(8)]public IntPtr Encoder;
        [FieldOffset(16)]public IntPtr Decoder;
        [FieldOffset(24)]public IntPtr Joiner;
        [FieldOffset(56)]public IntPtr Tokens;
        [FieldOffset(64)]public int Threads;
        [FieldOffset(72)]public IntPtr Provider;
        [FieldOffset(96)]public IntPtr Unit;
        [FieldOffset(BaseOffset+0)]public IntPtr Decode;
        [FieldOffset(BaseOffset+8)]public int Paths;
        [FieldOffset(BaseOffset+12)]public int Endpoint;
        [FieldOffset(BaseOffset+40)]public float Boost;
        [FieldOffset(BaseOffset+88)]public IntPtr Hints;
        [FieldOffset(BaseOffset+96)]public int HintLength;
    }
    const string Lib="sherpa-onnx-c-api.dll";
    const CallingConvention C=CallingConvention.Cdecl;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
    [DllImport(Lib,CallingConvention=C)]static extern IntPtr SherpaOnnxGetVersionStr();
    [DllImport(Lib,CallingConvention=C)]static extern IntPtr SherpaOnnxCreateOnlineRecognizer(ref Config config);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxDestroyOnlineRecognizer(IntPtr recognizer);
    [DllImport(Lib,CallingConvention=C)]static extern IntPtr SherpaOnnxCreateOnlineStream(IntPtr recognizer);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxDestroyOnlineStream(IntPtr stream);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxOnlineStreamAcceptWaveform(IntPtr stream,int rate,[In]float[] samples,int count);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxOnlineStreamInputFinished(IntPtr stream);
    [DllImport(Lib,CallingConvention=C)]static extern int SherpaOnnxIsOnlineStreamReady(IntPtr recognizer,IntPtr stream);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxDecodeOnlineStream(IntPtr recognizer,IntPtr stream);
    [DllImport(Lib,CallingConvention=C)]static extern IntPtr SherpaOnnxGetOnlineStreamResult(IntPtr recognizer,IntPtr stream);
    [DllImport(Lib,CallingConvention=C)]static extern void SherpaOnnxDestroyOnlineRecognizerResult(IntPtr result);
    static readonly Lazy<string> library=new Lazy<string>(delegate{
        if(IntPtr.Size!=8)throw new PlatformNotSupportedException("仅支持 Windows x64。");
        string root=AppDomain.CurrentDomain.BaseDirectory;
        foreach(var name in new[]{"onnxruntime.dll",Lib}){
            string path=Path.Combine(root,name);
            if(!File.Exists(path)||LoadLibraryEx(path,IntPtr.Zero,0x900)==IntPtr.Zero)
                throw new InvalidOperationException("无法装入随包的语音库。");
        }
        string v=Marshal.PtrToStringAnsi(SherpaOnnxGetVersionStr());
        if(v==null||v.TrimStart('v')!=VersionExpected)throw new InvalidOperationException("语音库版本不匹配。");
        return v;
    });
    public static string Version {get{return library.Value;}}
    IntPtr rec;
    static string Read(IntPtr p){
        if(p==IntPtr.Zero)return "";
        int n=0;while(n<8192&&Marshal.ReadByte(p,n)!=0)n++;
        if(n>=8192)throw new InvalidDataException();
        byte[] s=new byte[n];Marshal.Copy(p,s,0,n);
        return new UTF8Encoding(false,true).GetString(s).Trim();
    }
    public Online(string dir,int threads=1,string hints=null,float boost=1.4f){
        var v=Version;
        var strings=new List<IntPtr>();
        Func<string,IntPtr> utf=s=>{
            var bytes=Encoding.UTF8.GetBytes(s+"\0");
            var p=Marshal.AllocHGlobal(bytes.Length);strings.Add(p);
            Marshal.Copy(bytes,0,p,bytes.Length);return p;
        };
        Func<string,IntPtr> asset=name=>{
            var file=Path.Combine(dir,name);
            if(!File.Exists(file))throw new FileNotFoundException("语音模型缺少文件。",name);
            return utf(file);
        };
        try{
            var c=new Config{Rate=16000,Features=80,Threads=threads,Provider=utf("cpu"),Unit=utf("cjkchar"),
                Encoder=asset("encoder.onnx"),Decoder=asset("decoder.onnx"),Joiner=asset("joiner.onnx"),
                Tokens=asset("tokens.txt"),Decode=utf(hints==null?"greedy_search":"modified_beam_search"),Paths=4};
            if(hints!=null){c.Hints=utf(hints);c.HintLength=Encoding.UTF8.GetByteCount(hints);c.Boost=boost;}
            rec=SherpaOnnxCreateOnlineRecognizer(ref c);
            if(rec==IntPtr.Zero)throw new InvalidOperationException("无法初始化流式听写。");
        }finally{foreach(var p in strings)Marshal.FreeHGlobal(p);}
    }
    public void Dispose(){var ptr=Interlocked.Exchange(ref rec,IntPtr.Zero);if(ptr!=IntPtr.Zero)SherpaOnnxDestroyOnlineRecognizer(ptr);}
    public sealed class Lane : IDisposable {
        readonly Online model;
        IntPtr stream;
        public string Text="";
        public int Decodes;
        static readonly float[] padding=new float[10240];
        public Lane(Online owner){
            model=owner;
            if(owner.rec==IntPtr.Zero)throw new ObjectDisposedException("Online");
            stream=SherpaOnnxCreateOnlineStream(owner.rec);
            if(stream==IntPtr.Zero)throw new InvalidOperationException("无法创建听写会话。");
        }
        public void Feed(float[] samples,int n){
            if(stream==IntPtr.Zero||n<1||n>samples.Length)throw new ArgumentException();
            SherpaOnnxOnlineStreamAcceptWaveform(stream,16000,samples,n);
        }
        public bool Pump(CancellationToken token){
            if(stream==IntPtr.Zero||model.rec==IntPtr.Zero)throw new ObjectDisposedException("Lane");
            bool changed=false;
            while(SherpaOnnxIsOnlineStreamReady(model.rec,stream)!=0){
                token.ThrowIfCancellationRequested();
                SherpaOnnxDecodeOnlineStream(model.rec,stream);
                Decodes++;changed=true;
            }
            if(!changed)return false;
            IntPtr result=SherpaOnnxGetOnlineStreamResult(model.rec,stream);
            if(result==IntPtr.Zero)throw new InvalidDataException();
            try{string text=Read(Marshal.ReadIntPtr(result));if(text==Text)return false;Text=text;return true;}
            finally{SherpaOnnxDestroyOnlineRecognizerResult(result);}
        }
        public string Finish(CancellationToken token,int samples=10240){
            Feed(padding,samples);
            SherpaOnnxOnlineStreamInputFinished(stream);
            Pump(token);return Text;
        }
        public void Dispose(){var ptr=Interlocked.Exchange(ref stream,IntPtr.Zero);if(ptr!=IntPtr.Zero)SherpaOnnxDestroyOnlineStream(ptr);}
    }
}
}
