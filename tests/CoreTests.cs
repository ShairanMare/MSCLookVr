// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using MSCLookVR;

internal static class CoreTests
{
    private static int failures, count;
    private static string configDirectory;
    private static void Main(string[] args)
    {
        configDirectory=args[0];
        Directory.CreateDirectory(configDirectory);
        Run("Native/managed ABI sizes",delegate {
            Equal(48,Marshal.SizeOf(typeof(Matrix34)));
            Equal(64,Marshal.SizeOf(typeof(EyeInfo)));
            Equal(52,Marshal.SizeOf(typeof(PoseInfo)));
            Equal(64,Marshal.SizeOf(typeof(Matrix44)));
            Equal(60,(int)Marshal.OffsetOf(typeof(Matrix44),"m33"));
            Equal(48,(int)Marshal.OffsetOf(typeof(PoseInfo),"valid"));
        });
        Run("OpenVR translation flips only the Z axis",delegate {
            Matrix34 m=Identity(); m.m03=0.3f; m.m13=1.7f; m.m23=-2;
            Near(new V3(0.3f,1.7f,2),VrMath.Position(m));
        });
        Run("Identity and 180-degree rotations remain finite",delegate {
            SameRotation(Q4.Identity,VrMath.Rotation(Identity()));
            Matrix34 x=Identity(); x.m11=-1; x.m22=-1;
            SameRotation(new Q4(1,0,0,0),VrMath.Rotation(x));
            Matrix34 y=Identity(); y.m00=-1; y.m22=-1;
            SameRotation(new Q4(0,1,0,0),VrMath.Rotation(y));
            Matrix34 z=Identity(); z.m00=-1; z.m11=-1;
            SameRotation(new Q4(0,0,1,0),VrMath.Rotation(z));
        });
        Run("Head yaw turns the Unity view in the correct direction",delegate {
            Matrix34 m=Identity(); m.m00=0; m.m02=-1; m.m20=1; m.m22=0;
            Near(new V3(1,0,0),VrMath.Rotation(m).Rotate(new V3(0,0,1)));
        });
        Run("Head pitch and roll preserve handedness",delegate {
            Matrix34 pitch=Identity(); pitch.m11=0; pitch.m12=-1; pitch.m21=1; pitch.m22=0;
            Near(new V3(0,1,0),VrMath.Rotation(pitch).Rotate(new V3(0,0,1)));
            Matrix34 roll=Identity(); roll.m00=0; roll.m01=-1; roll.m10=1; roll.m11=0;
            Near(new V3(0,1,0),VrMath.Rotation(roll).Rotate(new V3(1,0,0)));
        });
        Run("Recenter removes yaw while preserving pitch",delegate {
            Q4 yaw=Axis(0,1,0,80), pitch=Axis(1,0,0,-25), raw=yaw*pitch;
            Q4 centered=VrMath.YawOnly(raw).Inverse*raw;
            SameRotation(pitch,centered);
        });
        Run("Looking vertically up does not create an undefined heading",delegate {
            Q4 yaw=VrMath.YawOnly(Axis(1,0,0,90));
            SameRotation(Q4.Identity,yaw);
        });
        Run("Seated position is relative to the recenter origin",delegate {
            V3 origin=new V3(2,1.6f,-3), raw=new V3(2.1f,1.6f,-3);
            Near(new V3(0,0,0.1f),Axis(0,1,0,90).Inverse.Rotate(raw-origin));
        });
        Run("Head rotation preserves headset IPD",delegate {
            Q4 turn=Axis(0,1,0,90);
            V3 left=turn.Rotate(new V3(-0.032f,0,0)), right=turn.Rotate(new V3(0.032f,0,0));
            Near(new V3(0,0,-0.064f),right-left);
        });
        Run("Repeated absolute pose conversion does not accumulate rotation",delegate {
            Matrix34 m=Identity(); m.m00=0.6f; m.m02=-0.8f; m.m20=0.8f; m.m22=0.6f;
            Q4 expected=VrMath.Rotation(m);
            for(int i=0;i<1000;i++) SameRotation(expected,VrMath.Rotation(m));
        });
        Run("Runtime asymmetric projection preserves the actual eye frustum",delegate {
            Matrix44 e=ProjectionFixture();e.m00=1;e.m02=0.2f;e.m11=1;e.m12=-0.1f;
            float n=0.1f;float[] m=VrMath.ProjectionFromRuntime(e,n,100);
            Near(-1,NdcX(m,-0.8f*n,-n));Near(1,NdcX(m,1.2f*n,-n));
            Near(1,NdcY(m,0.9f*n,-n));Near(-1,NdcY(m,-1.1f*n,-n));
        });
        Run("Near/far depth maps to Unity's expected projection range",delegate {
            Matrix44 e=ProjectionFixture();
            float[] m=VrMath.ProjectionFromRuntime(e,0.02f,2000);
            Near(-1,NdcZ(m,-0.02f));Near(1,NdcZ(m,-2000));
        });
        Run("Invalid projection data is rejected",delegate {
            Matrix44 e=new Matrix44();
            Throws(delegate { VrMath.ProjectionFromRuntime(e,0.1f,100); });
            e=ProjectionFixture();
            Throws(delegate { VrMath.ProjectionFromRuntime(e,0,100); });
            Throws(delegate { VrMath.ProjectionFromRuntime(e,1,0.5f); });
        });
        Run("Config creates rotation-only defaults",delegate {
            string path=Path.Combine(configDirectory,Config.FileName);
            if(File.Exists(path))File.Delete(path);
            Config c=Config.Load(configDirectory);
            if(c.TrackPosition || c.PanelOnStart || !c.FlipEyes || !File.Exists(path))throw new Exception("Unexpected defaults");
            Near(0.7f,c.ResolutionScale);
        });
        Run("Config reads custom controls and seated lean",delegate {
            Write("TrackPosition=true\nResolutionScale=0.5\nToggleKey=F5\nPanelKey=F6\nRecenterKey=F7\n");
            Config c=Config.Load(configDirectory);
            if(!c.TrackPosition || c.ToggleKey.ToString()!="F5")throw new Exception("Settings not applied");
            Near(0.5f,c.ResolutionScale);
        });
        Run("Config rejects NaN, bad ranges, invalid keys, duplicates and unknown settings",delegate {
            foreach(string text in new[]{"ResolutionScale=NaN","ResolutionScale=Infinity","MaxEyeDimension=8",
                "MaxLeanMeters=-1","PanelFramesPerSecond=0","ToggleKey=notakey","ToggleKey=None",
                "ToggleKey=F9","TypoSetting=true"}) {
                Write(text);Throws(delegate {Config.Load(configDirectory);});
            }
        });
        StereoTextureTests.Register(Run);
        ProjectionViewTests.Register(Run);
        Console.WriteLine(count+" test groups; "+failures+" failed.");
        Environment.ExitCode=failures==0 ? 0 : 1;
    }
    private static void Run(string name, Action test)
    {
        count++;
        try { test();Console.WriteLine("PASS "+name); }
        catch(Exception ex){failures++;Console.WriteLine("FAIL "+name+": "+ex.Message);}
    }
    private static Matrix34 Identity(){Matrix34 m=new Matrix34();m.m00=m.m11=m.m22=1;return m;}
    private static Matrix44 ProjectionFixture(){Matrix44 m=new Matrix44();m.m00=m.m11=1;m.m32=-1;return m;}
    private static Q4 Axis(float x,float y,float z,double degrees)
    { double a=degrees*Math.PI/360;return new Q4(x*(float)Math.Sin(a),y*(float)Math.Sin(a),z*(float)Math.Sin(a),(float)Math.Cos(a)); }
    private static void Near(float a,float b){if(float.IsNaN(b)||Math.Abs(a-b)>0.0001f)throw new Exception("Expected "+a+", got "+b);}
    private static void Near(V3 a,V3 b){Near(a.x,b.x);Near(a.y,b.y);Near(a.z,b.z);}
    private static void Equal(int a,int b){if(a!=b)throw new Exception("Expected "+a+", got "+b);}
    private static void SameRotation(Q4 a,Q4 b){Near(1,Math.Abs(a.x*b.x+a.y*b.y+a.z*b.z+a.w*b.w));}
    private static void Throws(Action action){try{action();}catch(ArgumentException){return;}catch(FormatException){return;}throw new Exception("Expected a validation exception");}
    private static float NdcX(float[] m,float x,float z){return (m[0]*x+m[2]*z)/(-z);}
    private static float NdcY(float[] m,float y,float z){return (m[5]*y+m[6]*z)/(-z);}
    private static float NdcZ(float[] m,float z){return (m[10]*z+m[11])/(-z);}
    private static void Write(string text){File.WriteAllText(Path.Combine(configDirectory,Config.FileName),text);}
}
