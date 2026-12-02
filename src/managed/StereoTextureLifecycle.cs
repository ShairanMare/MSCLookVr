// SPDX-License-Identifier: GPL-3.0-only
using System;

namespace MSCLookVR
{
    // Separates the frame/resource transaction from Unity so loss and handle
    // replacement can be tested without pretending to run a graphics device.
    internal interface IEyeFrameTarget
    {
        bool IsCreated { get; }
        bool Recreate();
        IntPtr NativePointer();
    }

    internal sealed class StereoTextureLifecycle
    {
        private readonly IEyeFrameTarget[] targets;
        private readonly Action<IntPtr,IntPtr> bind;
        private bool prepared;
        private int renderedMask, forcedMask;

        public StereoTextureLifecycle(IEyeFrameTarget left, IEyeFrameTarget right, Action<IntPtr,IntPtr> binder)
        {
            if (left==null || right==null || binder==null) throw new ArgumentNullException();
            targets=new IEyeFrameTarget[] {left,right};
            bind=binder;
        }

        public void RequestRecreation() { forcedMask=3; prepared=false; renderedMask=0; }

        public bool PrepareFrame(out int recreatedMask)
        {
            prepared=false;
            renderedMask=0;
            recreatedMask=0;
            bool ready=true;
            for (int i=0;i<2;i++) {
                int bit=1<<i;
                if ((forcedMask&bit)!=0 || !targets[i].IsCreated) {
                    if (targets[i].Recreate() && targets[i].IsCreated) {
                        recreatedMask|=bit;
                        forcedMask&=~bit;
                    } else {
                        forcedMask|=bit;
                        ready=false;
                    }
                }
            }
            prepared=ready && targets[0].IsCreated && targets[1].IsCreated;
            return prepared;
        }

        public void EyeRendered(int eye)
        {
            if (eye<0 || eye>1) throw new ArgumentOutOfRangeException("eye");
            if (!prepared) throw new InvalidOperationException("Eye rendering requires a prepared stereo frame.");
            renderedMask|=1<<eye;
        }

        public bool PublishRenderedFrame()
        {
            if (!prepared || renderedMask!=3) return false;
            prepared=false;
            if (!BothCreated()) { RequestRecreation(); return false; }
            IntPtr left=targets[0].NativePointer();
            if (left==IntPtr.Zero || !BothCreated()) { RequestRecreation(); return false; }
            IntPtr right=targets[1].NativePointer();
            if (right==IntPtr.Zero || !BothCreated()) { RequestRecreation(); return false; }
            // Refresh every rendered pair, even if a driver reused an address.
            // A recreated Unity SRV can otherwise leave native code holding an
            // old resource while the next frame renders into a different one.
            bind(left,right);
            return true;
        }

        private bool BothCreated() { return targets[0].IsCreated && targets[1].IsCreated; }
    }
}
