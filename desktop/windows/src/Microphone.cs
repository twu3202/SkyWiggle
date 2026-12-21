using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Wiggle {
// Single-use microphone. Only the pump thread ever touches a waveIn device or
// its native buffers. WinMM signals a kernel event, never a managed callback.
internal sealed class Microphone : IDisposable {
    const uint Mapper=0xffffffff,CallbackEvent=0x50000,Done=1,InQueue=16;
    const int FiveMs=160,Count=32;
    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct Format {
        public ushort Tag,Channels;
        public uint Rate,BytesPerSecond;
        public ushort BlockAlign,Bits,Extra;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Header {
        public IntPtr Data;
        public uint Length,Recorded;
        public UIntPtr User;
        public uint Flags,Loops;
        public IntPtr Next;
        public UIntPtr Reserved;
    }
    static readonly int HeaderSize=Marshal.SizeOf(typeof(Header));
    static readonly int FlagOffset=Marshal.OffsetOf(typeof(Header),"Flags").ToInt32();
    static readonly int RecordedOffset=Marshal.OffsetOf(typeof(Header),"Recorded").ToInt32();

    [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr device,uint id,ref Format format,
        IntPtr callback,UIntPtr instance,uint flags);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr device);
    [DllImport("winmm.dll")] static extern uint waveInStop(IntPtr device);
    [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr device);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr device,IntPtr header,int size);
    [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr device);

    readonly Action<byte[]> onBlock;
    readonly Action<Exception> fail;
    readonly object gate=new object();
    Thread worker;
    AutoResetEvent wake;
    volatile bool stopping;
    bool ready;
    Exception startupError;

    public Microphone(Action<byte[]> onBlock,Action<Exception> fail){
        if(onBlock==null)throw new ArgumentNullException("onBlock");
        if(fail==null)throw new ArgumentNullException("fail");
        this.onBlock=onBlock;this.fail=fail;
    }

    // Initialization errors are synchronous. After a successful start the
    // error sink runs at most once, after the device has been shut down.
    public void Start(){
        lock(gate){
            if(stopping)throw new ObjectDisposedException("Microphone");
            if(worker!=null)throw new InvalidOperationException("麦克风已启动。");
            worker=new Thread(Pump){IsBackground=true,Name="SkyWiggle PCM"};
            try{worker.Start();}
            catch{worker=null;throw;}
            while(!ready && !stopping)Monitor.Wait(gate);
            if(startupError!=null)throw new InvalidOperationException("无法启动麦克风。"+startupError.Message,startupError);
            if(stopping)throw new ObjectDisposedException("Microphone");
        }
    }
    public void RequestStop(){
        lock(gate){
            stopping=true;
            if(wake!=null)wake.Set();
            Monitor.PulseAll(gate);
        }
    }
    public void Dispose(){
        Thread owner;
        lock(gate){
            stopping=true;
            owner=worker;
            if(wake!=null)wake.Set();
            Monitor.PulseAll(gate); // also release Start if a driver is slow to open
        }
        // A sink may cancel its own stream. Never wait on our own thread or
        // indefinitely on an unresponsive device. If the deadline expires,
        // the pump retains sole ownership until the outstanding call returns.
        if(owner!=null && owner!=Thread.CurrentThread)owner.Join(500);
    }

    static void Check(uint result,string operation){
        if(result!=0)throw new InvalidOperationException(operation+" (WinMM "+result+")");
    }

    sealed class Device {
        public IntPtr Handle;
        public readonly IntPtr[] Buffers=new IntPtr[Count];
        readonly bool[] prepared=new bool[Count];
        public readonly int Bytes;
        public Device(int bytes){Bytes=bytes;}

        public void Open(AutoResetEvent signal){
            var format=new Format{Tag=1,Channels=1,Rate=16000,BytesPerSecond=32000,BlockAlign=2,Bits=16};
            IntPtr opened;
            Check(waveInOpen(out opened,Mapper,ref format,signal.SafeWaitHandle.DangerousGetHandle(),
                             UIntPtr.Zero,CallbackEvent),"waveInOpen");
            Handle=opened;
        }
        public uint Queue(int i){
            IntPtr header=Buffers[i];
            if(header==IntPtr.Zero){
                Buffers[i]=header=Marshal.AllocHGlobal(HeaderSize+Bytes);
                var initial=new Header{Data=IntPtr.Add(header,HeaderSize),Length=(uint)Bytes};
                Marshal.StructureToPtr(initial,header,false);
                uint result=waveInPrepareHeader(Handle,header,HeaderSize);
                if(result!=0)return result;
                prepared[i]=true;
            }
            Marshal.WriteInt32(header,RecordedOffset,0);
            return waveInAddBuffer(Handle,header,HeaderSize);
        }
        public bool Complete(int i){
            uint flags=(uint)Marshal.ReadInt32(Buffers[i],FlagOffset);
            return (flags&(Done|InQueue))==Done;
        }
        public byte[] Receive(int i){
            IntPtr header=Buffers[i];
            int length=Marshal.ReadInt32(header,RecordedOffset);
            if(length!=Bytes)throw new InvalidOperationException("麦克风返回了不完整的音频块。");
            var pcm=new byte[length];
            Marshal.Copy(IntPtr.Add(header,HeaderSize),pcm,0,length);
            Check(Queue(i),"waveInAddBuffer");
            return pcm;
        }

        public void Close(){
            if(Handle==IntPtr.Zero)return;
            // Reset returns queued buffers. A driver can transiently report
            // WAVERR_STILLPLAYING. Never free memory while it still owns it.
            waveInStop(Handle);
            uint result=0;
            for(int attempt=0;attempt<5;attempt++){
                waveInReset(Handle);
                for(int i=0;i<Count;i++){
                    if(Buffers[i]==IntPtr.Zero)continue;
                    if(prepared[i] && waveInUnprepareHeader(Handle,Buffers[i],HeaderSize)!=0)continue;
                    Marshal.FreeHGlobal(Buffers[i]);
                    Buffers[i]=IntPtr.Zero;
                }
                result=waveInClose(Handle);
                if(result==0){
                    Handle=IntPtr.Zero;
                    for(int i=0;i<Count;i++)if(Buffers[i]!=IntPtr.Zero){
                        Marshal.FreeHGlobal(Buffers[i]);Buffers[i]=IntPtr.Zero;
                    }
                    return;
                }
                Thread.Sleep(10);
            }
            Check(result,"waveInClose");
        }
    }

    void Pump(){
        Device device=null;
        Exception error=null;
        bool running=false;
        try{
            lock(gate){
                if(stopping)return;
                wake=new AutoResetEvent(false);
            }
            for(int bytes=FiveMs;;bytes*=2){
                if(stopping)return;
                device=new Device(bytes);
                device.Open(wake);
                uint result=0;
                for(int i=0;i<Count && result==0;i++){
                    if(stopping)return;
                    result=device.Queue(i);
                }
                if(result==0)break;
                // Retry only a rejected short buffer, never a device access error.
                if(bytes!=FiveMs || (result!=8 && result!=11 && result!=32))
                    Check(result,"waveInPrepareHeader/waveInAddBuffer");
                device.Close();
            }
            if(stopping)return;
            Check(waveInStart(device.Handle),"waveInStart");
            lock(gate){
                if(stopping)return;
                running=ready=true;
                Monitor.PulseAll(gate);
            }
            int next=0;
            var idle=Stopwatch.StartNew();
            while(!stopping){
                if(!device.Complete(next)){
                    // Notifications can coalesce or include OPEN/CLOSE.
                    if(idle.ElapsedMilliseconds>3000)throw new TimeoutException("麦克风未返回音频。");
                    wake.WaitOne(100);
                    continue;
                }
                if(device.Complete((next+Count-1)%Count))
                    throw new InvalidOperationException("麦克风缓冲区已满，音频可能不连续。");
                var pcm=device.Receive(next);
                next=(next+1)%Count;
                idle.Restart();
                if(!stopping)onBlock(pcm);
            }
        }catch(Exception ex){error=ex;}
        finally{
            try{if(device!=null)device.Close();}
            catch(Exception ex){error=ex;}
            lock(gate){
                if(wake!=null){
                    // If a defective driver refused Close, its event and any
                    // still-prepared blocks must remain valid until process exit.
                    if(device!=null && device.Handle!=IntPtr.Zero)wake.SafeWaitHandle.SetHandleAsInvalid();
                    wake.Dispose();wake=null;
                }
                if(!running){startupError=error;ready=true;Monitor.PulseAll(gate);}
            }
        }
        if(error!=null && !stopping){
            try{fail(error);}catch(Exception){}
        }
    }
}
}
