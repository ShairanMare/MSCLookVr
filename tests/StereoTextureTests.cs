// SPDX-License-Identifier: GPL-3.0-only
using System;
using MSCLookVR;

internal static class StereoTextureTests
{
    private sealed class FakeTarget : IEyeFrameTarget
    {
        public bool Created=true, AllowCreate=true;
        public int Recreates, PointerReads;
        public IntPtr Pointer;
        public Action OnPointer;
        public FakeTarget(int pointer) { Pointer=new IntPtr(pointer); }
        public bool IsCreated { get { return Created; } }
        public bool Recreate()
        {
            Recreates++;
            Created=AllowCreate;
            if (Created) Pointer=new IntPtr(Pointer.ToInt64()+100);
            return Created;
        }
        public IntPtr NativePointer()
        {
            PointerReads++;
            if (OnPointer!=null) OnPointer();
            return Pointer;
        }
    }

    public static void Register(Action<string,Action> run)
    {
        run("Eye resources are not published before both renders or twice per frame",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate { binds++; });
            Require(!life.PublishRenderedFrame(),"publishing before preparation");
            Require(life.PrepareFrame(out mask),"prepare");
            Require(!life.PublishRenderedFrame(),"publishing before either render");
            life.EyeRendered(0);Require(!life.PublishRenderedFrame(),"publishing only one eye");
            life.EyeRendered(1);Require(life.PublishRenderedFrame(),"publishing the rendered pair");
            Require(!life.PublishRenderedFrame() && binds==1,"duplicate publication");
        });
        run("Lost eye is recreated and fresh resource references replace the previous frame",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);IntPtr boundLeft=IntPtr.Zero;int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate(IntPtr left,IntPtr right){boundLeft=left;binds++;});
            Require(life.PrepareFrame(out mask),"initial prepare");RenderBoth(life);Require(life.PublishRenderedFrame(),"initial publish");
            l.Created=false;
            Require(life.PrepareFrame(out mask) && mask==1,"only the lost left target should be recreated");
            Require(l.Recreates==1 && r.Recreates==0,"unexpected recreation");
            RenderBoth(life);Require(life.PublishRenderedFrame(),"recovered publish");
            Require(boundLeft==l.Pointer && boundLeft!=new IntPtr(1) && binds==2,"stale native resource reference");
        });
        run("A failed allocation skips publication and can recover on a later frame",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);l.Created=false;l.AllowCreate=false;int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;});
            Require(!life.PrepareFrame(out mask) && !life.PublishRenderedFrame(),"failed allocation must not publish");
            bool rejected=false;try{life.EyeRendered(0);}catch(InvalidOperationException){rejected=true;}
            Require(rejected && binds==0,"unprepared rendering must be rejected");
            l.AllowCreate=true;Require(life.PrepareFrame(out mask),"later allocation retry");
            RenderBoth(life);Require(life.PublishRenderedFrame() && binds==1,"allocation recovery");
        });
        run("Loss during rendering requires recreation and rendering again before publication",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;});
            Require(life.PrepareFrame(out mask),"prepare");RenderBoth(life);r.Created=false;
            Require(!life.PublishRenderedFrame() && binds==0,"lost rendered target must not be submitted");
            Require(life.PrepareFrame(out mask) && mask==3,"restore the stereo pair");
            Require(!life.PublishRenderedFrame(),"new but unrendered images must not be submitted");
            RenderBoth(life);Require(life.PublishRenderedFrame() && binds==1,"restored images");
        });
        run("A missing native pointer skips submission and requests target recreation",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(0);int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;});
            Require(life.PrepareFrame(out mask),"prepare");RenderBoth(life);
            Require(!life.PublishRenderedFrame() && binds==0,"zero native pointer");
            Require(life.PrepareFrame(out mask) && mask==3,"recreate after the zero pointer");
            RenderBoth(life);Require(life.PublishRenderedFrame() && binds==1,"recovered native pointers");
        });
        run("Native bindings refresh every rendered pair even when addresses are reused",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;});
            for(int i=0;i<2;i++){
                Require(life.PrepareFrame(out mask),"prepare");RenderBoth(life);Require(life.PublishRenderedFrame(),"publish");
            }
            Require(binds==2 && l.PointerReads==2 && r.PointerReads==2,"cached addresses must not suppress rebinding");
        });
        run("Loss while refreshing the first pointer prevents reading or publishing the other eye",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);int binds=0,mask;
            l.OnPointer=delegate {r.Created=false;};
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;});
            Require(life.PrepareFrame(out mask),"prepare");RenderBoth(life);
            Require(!life.PublishRenderedFrame() && binds==0 && r.PointerReads==0,"do not implicitly recreate an unrendered second eye");
        });
        run("Native binding failures propagate and cannot publish the same frame again",delegate {
            FakeTarget l=new FakeTarget(1),r=new FakeTarget(2);int binds=0,mask;
            StereoTextureLifecycle life=new StereoTextureLifecycle(l,r,delegate {binds++;throw new InvalidOperationException("native failure");});
            Require(life.PrepareFrame(out mask),"prepare");RenderBoth(life);
            bool failed=false;try{life.PublishRenderedFrame();}catch(InvalidOperationException){failed=true;}
            Require(failed && binds==1 && !life.PublishRenderedFrame(),"native failure must not be hidden or retried as a duplicate frame");
        });
    }
    private static void RenderBoth(StereoTextureLifecycle life) { life.EyeRendered(0);life.EyeRendered(1); }
    private static void Require(bool condition,string message) { if(!condition)throw new Exception(message); }
}
