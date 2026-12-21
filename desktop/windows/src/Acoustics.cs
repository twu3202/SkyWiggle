using System;
namespace Wiggle {
// 80 signed samples per block, mono, 16 kHz. No future samples or transcript.
internal sealed class Acoustics {
    int total,begin,voiced,last,lastBurst,burstStart,priorGap;
    double max,noise=8,avg,prior,fall;
    readonly double[] history=new double[40];
    public int TailQuiet {get;private set;}
    public int Quiet {get{return last>0?(total-last)*5:0;}}
    public double[] Push(byte[] pcm,int offset){
        double sq=0,peak=0;
        for(int j=offset;j<offset+160;j+=2){
            double sample=(short)(pcm[j]|(pcm[j+1]<<8));
            sq+=sample*sample;
            peak=Math.Max(peak,Math.Abs(sample));
        }
        double rms=Math.Sqrt(sq/80);
        total++;
        if(begin==0){
            if(peak<Math.Max(240,noise*7)){
                noise=.83*noise+.17*rms;
                return null;
            }
            begin=total;
        }
        max=Math.Max(max,peak);
        TailQuiet=peak<=Math.Max(16,Math.Max(noise*2.05,max*.002))?TailQuiet+5:0;
        history[total%40]=rms;
        if(peak>=Math.Max(Math.Max(16,max*.002),noise*4.5)){
            if(last==0||total-last>5){
                priorGap=last==0?0:total-last-1;
                burstStart=total;
            }
            lastBurst=total-burstStart+1;
            last=total;voiced++;
            prior=avg;avg=.76*avg+.24*rms;
            return null;
        }
        if(last==0||voiced<30||Quiet>120)return null;
        if(Quiet==5){
            double near=0,far=0;
            for(int j=0;j<16;j++){
                double a=history[(last-j+40)%40];
                if(j<4)near+=a/4;else far+=a/12;
            }
            fall=Math.Log((1+far)/(1+near));
        }
        return new double[]{Quiet,(total-begin)*5,voiced*5,priorGap*5,lastBurst*5,
            (double)voiced/(last-begin+1),Math.Log((1+avg)/(1+noise)),
            Math.Log((1+prior)/(1+avg)),fall,Math.Log((1+max)/(1+avg))};
    }
}
}
