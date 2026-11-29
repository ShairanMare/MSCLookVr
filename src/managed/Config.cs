// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace MSCLookVR
{
    internal sealed class Config
    {
        public float ResolutionScale=0.70f;
        public int MaxEyeDimension=2048;
        public bool TrackPosition=false;
        public float MaxLeanMeters=0.35f;
        public bool FlipEyes=false;
        public bool FlipPanel=true;
        public bool PanelOnStart=false;
        public int PanelFramesPerSecond=10;
        public bool AimDot=true;
        public string CameraName="FPSCamera";
        public KeyCode ToggleKey=KeyCode.F8;
        public KeyCode PanelKey=KeyCode.F9;
        public KeyCode RecenterKey=KeyCode.F10;
        public const string FileName="MSCLookVR.ini";

        public static Config Load(string folder)
        {
            Config c=new Config();
            string path=Path.Combine(folder,FileName);
            if (!File.Exists(path)) {
                File.WriteAllText(path,
                    "# MSC Look VR 0.1.1 - edit while VR is off; F8 reloads this file.\r\n"+
                    "ResolutionScale=0.70\r\nMaxEyeDimension=2048\r\n"+
                    "# false gives rotation-only head tracking.\r\nTrackPosition=false\r\nMaxLeanMeters=0.35\r\n"+
                    "FlipEyes=false\r\nFlipPanel=true\r\nPanelOnStart=false\r\nPanelFramesPerSecond=10\r\n"+
                    "AimDot=true\r\nCameraName=FPSCamera\r\nToggleKey=F8\r\nPanelKey=F9\r\nRecenterKey=F10\r\n");
                return c;
            }
            int lineNumber=0;
            foreach (string raw in File.ReadAllLines(path)) {
                lineNumber++;
                string line=raw.Trim();
                if (line.Length==0 || line.StartsWith("#") || line.StartsWith(";") || line.StartsWith("[")) continue;
                int index=line.IndexOf('=');
                if (index<1) throw new FormatException("Invalid setting on line "+lineNumber+" of "+path);
                string key=line.Substring(0,index).Trim().ToLowerInvariant();
                string value=line.Substring(index+1).Trim();
                try {
                    switch (key) {
                        case "resolutionscale": c.ResolutionScale=Number(value); break;
                        case "maxeyedimension": c.MaxEyeDimension=int.Parse(value,CultureInfo.InvariantCulture); break;
                        case "trackposition": c.TrackPosition=bool.Parse(value); break;
                        case "maxleanmeters": c.MaxLeanMeters=Number(value); break;
                        case "flipeyes": c.FlipEyes=bool.Parse(value); break;
                        case "flippanel": c.FlipPanel=bool.Parse(value); break;
                        case "panelonstart": c.PanelOnStart=bool.Parse(value); break;
                        case "panelframespersecond": c.PanelFramesPerSecond=int.Parse(value,CultureInfo.InvariantCulture); break;
                        case "aimdot": c.AimDot=bool.Parse(value); break;
                        case "cameraname": c.CameraName=value; break;
                        case "togglekey": c.ToggleKey=Key(value); break;
                        case "panelkey": c.PanelKey=Key(value); break;
                        case "recenterkey": c.RecenterKey=Key(value); break;
                        default: throw new FormatException("Unknown setting: "+key);
                    }
                } catch (Exception ex) {
                    throw new FormatException("Setting on line "+lineNumber+": "+ex.Message,ex);
                }
            }
            if (float.IsNaN(c.ResolutionScale) || float.IsInfinity(c.ResolutionScale) || c.ResolutionScale<0.25f || c.ResolutionScale>1.5f)
                throw new FormatException("ResolutionScale must be between 0.25 and 1.5.");
            if (c.MaxEyeDimension<512 || c.MaxEyeDimension>4096)
                throw new FormatException("MaxEyeDimension must be between 512 and 4096.");
            if (float.IsNaN(c.MaxLeanMeters) || float.IsInfinity(c.MaxLeanMeters) || c.MaxLeanMeters<0 || c.MaxLeanMeters>1)
                throw new FormatException("MaxLeanMeters must be between 0 and 1.");
            if (c.PanelFramesPerSecond<1 || c.PanelFramesPerSecond>30)
                throw new FormatException("PanelFramesPerSecond must be between 1 and 30.");
            if (c.ToggleKey==c.PanelKey || c.ToggleKey==c.RecenterKey || c.PanelKey==c.RecenterKey)
                throw new FormatException("ToggleKey, PanelKey and RecenterKey must be different keys.");
            return c;
        }
        private static float Number(string value) { return float.Parse(value,CultureInfo.InvariantCulture); }
        private static KeyCode Key(string value)
        {
            KeyCode key=(KeyCode)Enum.Parse(typeof(KeyCode),value,true);
            if (key==KeyCode.None || !Enum.IsDefined(typeof(KeyCode),key)) throw new FormatException("Unknown key: "+value);
            return key;
        }
    }
}
