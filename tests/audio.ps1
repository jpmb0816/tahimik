# Mixes a computer voice with synthetic music, then checks what every profile removes and keeps.
# -Only runs some of the cases, for example: -Only lock,tone
param([string]$App="$PSScriptRoot\..\dist\Windows\Tahimik.exe",[string[]]$Only)
$ErrorActionPreference='Stop'; $Only=@($Only -split ',' | Where-Object { $_ })
$App=(Resolve-Path $App).Path; $dir=Join-Path $env:TEMP "tahimik-test-$PID"; New-Item -ItemType Directory $dir | Out-Null
Add-Type -AssemblyName System.Speech
Add-Type @"
using System;using System.IO;
public static class Mix{
  public static float[] Read(string f){var b=File.ReadAllBytes(f);int p=12,fmt=1;while(true){string id=System.Text.Encoding.ASCII.GetString(b,p,4);int n=BitConverter.ToInt32(b,p+4);if(id=="fmt ")fmt=BitConverter.ToInt16(b,p+8);if(id=="data"){int w=fmt==3?4:2;n=Math.Min(n,b.Length-p-8);var x=new float[n/w];for(int i=0;i<x.Length;i++)x[i]=w==4?BitConverter.ToSingle(b,p+8+i*4):BitConverter.ToInt16(b,p+8+i*2)/32768f;return x;}p+=8+n+(n&1);}}
  // Four seconds of music alone, then music with the voice.
  public static int Write(string voice,string file){var v=Read(voice);int lead=48000*4,len=lead+v.Length;var x=new float[len];var r=new Random(1);double low=0;double[] notes={110,165,220,277,330,440};
    for(int i=0;i<len;i++){double t=i/48000.0,s=0;foreach(var n in notes)s+=Math.Sin(2*Math.PI*n*(1+(int)(t*2)%3*.125)*t);double beat=Math.Exp(-(t*2%1)*12);low+=((r.NextDouble()*2-1)-low)*.4;x[i]=(float)(.018*s+.12*beat*Math.Sin(2*Math.PI*60*t)+.05*beat*low+(i>=lead?v[i-lead]*.5:0));}
    using(var w=new BinaryWriter(File.Create(file))){w.Write(new char[]{'R','I','F','F'});w.Write(36+len*2);w.Write("WAVEfmt ".ToCharArray());w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(48000);w.Write(96000);w.Write((short)2);w.Write((short)16);w.Write("data".ToCharArray());w.Write(len*2);foreach(var s in x)w.Write((short)(Math.Max(-1,Math.Min(1,s))*32767));}return len;}
  public static double Edge(float[] x){var d=new float[x.Length];for(int i=1;i<x.Length;i++)d[i]=x[i]-x[i-1];return Db(d,0,d.Length)-Db(x,0,x.Length);}
  public static double Db(float[] x,int a,int b){double s=0;b=Math.Min(b,x.Length);for(int i=a;i<b;i++)s+=x[i]*x[i];return 10*Math.Log10(s/(b-a)+1e-12);}
}
"@
function Invoke-App { $p=Start-Process $App -ArgumentList ($args | ForEach-Object {"""$_"""}) -WorkingDirectory $dir -Wait -PassThru -WindowStyle Hidden; if ($p.ExitCode) { throw "$($args[0]) $($args[1]) failed with $($p.ExitCode)" } }
try {
    $say=[Speech.Synthesis.SpeechSynthesizer]::new(); $say.SetOutputToWaveFile("$dir\voice.wav",[Speech.AudioFormat.SpeechAudioFormatInfo]::new(48000,'Sixteen','Mono'))
    $say.Speak('Hello, this is a test of the microphone while loud music is playing in the room. Every profile must keep these words and remove the music behind them. One, two, three, four, five.'); $say.Dispose()
    $length=[Mix]::Write("$dir\voice.wav","$dir\mix.wav"); $in=[Mix]::Read("$dir\mix.wav"); $voice=[Mix]::Read("$dir\voice.wav"); $spoken=[Mix]::Db($voice,0,$voice.Length)-6.02
    Invoke-App --enroll "$dir\voice.wav" "$dir\sample.wav"
    # Profile and the least noise reduction in dB it must reach.
    foreach ($case in @('off',-1),@('lite',10),@('natural',12),@('balanced',35),@('music',35),@('lock',35),@('lock+gpu',35),@('lock+gpufail',35)) {
        $name=$case[0]; if ($Only -and $name -notin $Only) { continue }; Invoke-App --process $name "$dir\mix.wav" "$dir\$name.wav" "$dir\sample.wav"
        $out=[Mix]::Read("$dir\$name.wav"); $cut=[Mix]::Db($in,96000,182400)-[Mix]::Db($out,96000,182400); $kept=[Mix]::Db($out,192000,$length)-$spoken
        '{0,-9} music reduced {1,5:F1} dB, voice level changed {2,5:F1} dB. {3}' -f $name,$cut,$kept,(Get-Content "$dir\$name.wav.txt")
        if ($cut -lt $case[1]) { throw "$name removed too little" }
        if ($name -ne 'off' -and [Math]::Abs($kept) -gt 6) { throw "$name damaged the voice" }
    }
    # The fader must change the level, and Lo and Hi must move the balance between bass and treble.
    if ($Only -and 'tone' -notin $Only) { 'Selected audio tests passed'; return }
    $tones=@{}; foreach ($t in '0,0,0','0,0,-12','-1,0,0','1,0,0') { Invoke-App --process "off+voice:$t" "$dir\voice.wav" "$dir\tone.wav"; $tones[$t]=[Mix]::Read("$dir\tone.wav") }
    $n=$tones['0,0,0'].Length; $fader=[Mix]::Db($tones['0,0,-12'],4800,$n)-[Mix]::Db($tones['0,0,0'],4800,$n)
    $lo=[Mix]::Edge($tones['-1,0,0']); $mid=[Mix]::Edge($tones['0,0,0']); $hi=[Mix]::Edge($tones['1,0,0'])
    'fader -12 gave {0:F1} dB. Treble balance: Lo {1:F1}, center {2:F1}, Hi {3:F1} dB' -f $fader,$lo,$mid,$hi
    if ([Math]::Abs($fader+12) -gt 1 -or $lo -gt $mid-3 -or $hi -lt $mid+3) { throw 'Voice color or gain is wrong' }
    'Audio tests passed'
} finally { Remove-Item -Recurse -Force $dir }
