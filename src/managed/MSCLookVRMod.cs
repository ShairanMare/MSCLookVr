// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using MSCLoader;
using UnityEngine;

namespace MSCLookVR
{
    public sealed class MSCLookVRMod : Mod
    {
        private GameObject host;
        public override string ID { get { return "MSCLookVR"; } }
        public override string Name { get { return "MSC Look VR (experimental)"; } }
        public override string Author { get { return "OpenAI ChatGPT"; } }
        public override string Version { get { return "0.1.3"; } }
        public override string Description { get { return "Experimental seated SteamVR view with normal game controls. F8: VR, F9: desktop panel, F10: recenter. AI-generated; headset testing required."; } }

        public override void ModSetup()
        {
            SetupFunction(Setup.PostLoad,Loaded);
            SetupFunction(Setup.OnMenuLoad,Unloaded);
            SetupFunction(Setup.OnSave,Unloaded);
        }
        private void Loaded()
        {
            Unloaded();
            try {
                string folder=ModLoader.GetModAssetsFolder(this);
                Directory.CreateDirectory(folder);
                host=new GameObject("MSCLookVR Driver");
                host.hideFlags=HideFlags.DontSave;
                host.AddComponent<VrDriver>().Initialize(folder);
            } catch (Exception ex) {
                ModConsole.Error("[MSC Look VR] Could not create the VR driver: "+ex.Message);
                Unloaded();
            }
        }
        private void Unloaded()
        {
            if (host!=null) {
                VrDriver driver=host.GetComponent<VrDriver>();
                if (driver!=null) driver.StopVR(false);
                UnityEngine.Object.Destroy(host);
                host=null;
            }
        }
    }
}
