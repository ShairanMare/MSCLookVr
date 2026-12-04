// SPDX-License-Identifier: GPL-3.0-only
using UnityEngine;

namespace MSCLookVR
{
    // Apply the same matrices at the actual camera callbacks, rather than
    // relying on a disabled camera to refresh a transform-derived view cache.
    public sealed class EyeRenderGuard : MonoBehaviour
    {
        private Camera eye;
        private Matrix4x4 projection,view;
        private bool configured;
        public bool SawPreRender { get; private set; }
        public Matrix4x4 ObservedProjection { get; private set; }
        public Matrix4x4 ObservedView { get; private set; }
        public Matrix4x4 RequestedView { get { return view; } }

        public void Prepare(Camera camera,Matrix4x4 eyeProjection,Matrix4x4 eyeView)
        {
            eye=camera; projection=eyeProjection; view=eyeView;
            configured=true; SawPreRender=false;
            Apply();
        }
        private void Apply()
        {
            if (!configured || eye==null) return;
            eye.projectionMatrix=projection;
            eye.worldToCameraMatrix=view;
        }
        private void OnPreCull() { Apply(); }
        private void OnPreRender()
        {
            Apply();
            if (eye==null) return;
            SawPreRender=true;
            ObservedProjection=eye.projectionMatrix;
            ObservedView=eye.worldToCameraMatrix;
        }
    }
}
