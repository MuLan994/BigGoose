using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

internal sealed partial class Launcher {
    // Only values in this table can cross the WebView boundary. An omitted
    // preference leaves the child's inherited environment exactly as it was.
    static readonly Dictionary<string,string> DeviceChoices = new Dictionary<string,string>(StringComparer.Ordinal) {
        {"gameLanguage","auto|en-US|fr-FR|de-DE|it-IT|es-ES|es-MX|pt-BR|pt-PT|ru-RU|pl-PL|ko-KR|zh-CN|zh-TW"},
        {"skipIntro","on|off"},
        {"weatherFix","on|off"},
        {"ultrawide","on|off"},
        {"vsync","on|off"},
        {"allowTearing","on|off"},
        {"asyncCompute","on|off"},
        {"shadowSync","full|serial|parallel"},
        {"reflectionFix","safe|original"},
        {"shoreFix","safe|targeted"},
        {"urgentReads","on|off"},
        {"lowMemory","on|off"},
        {"motionGuard","adaptive|off"},
        {"dlssPreset","M|L|K|J|E|D|C|B|A"},
        {"mipBias","auto|auto-soft|-2|-1.5|-1|-0.75|-0.5|-0.25|0|0.25|0.5|0.75|1|1.5|2"},
        {"gpuCrashDiagnostics","off|hw|on"},
        {"audioTiming","on|off"},
        {"dsTriggers","on|off"},
        {"dsTriggerStrength","weak|medium|strong"},
        {"dsLightbar","dynamic|off|blue|red|amber|magenta|white"},
        {"dsHaptics","on|off"}
    };

    internal static void ApplyDeviceOptions(ProcessStartInfo cmd, Dictionary<string,object> req) {
        object payload;
        if(req==null || !req.TryGetValue("deviceOptions",out payload) || payload==null) return;
        var options=payload as Dictionary<string,object>;
        if(options==null) throw new InvalidDataException("设备设置格式无效。");
        foreach(var pair in options) {
            string allowed;
            var value=pair.Value as string;
            if(!DeviceChoices.TryGetValue(pair.Key,out allowed) || value==null ||
               Array.IndexOf(allowed.Split('|'),value)<0)
                throw new InvalidDataException("设备设置值无效，请恢复默认设置。");
        }
        var env=cmd.EnvironmentVariables;
        foreach(var pair in options) {
            var value=(string)pair.Value;
            bool on=value=="on";
            switch(pair.Key) {
                case "gameLanguage":
                    if(value=="auto") env.Remove("LARP_GAME_LANGUAGE");
                    else env["LARP_GAME_LANGUAGE"]=value;
                    break;
                case "skipIntro":
                    // The runtime only accepts this through its title argument tail.
                    if(on) cmd.Arguments+=" -- -skipToIIS";
                    break;
                case "weatherFix": env["LARP_WEATHER_FIX"]=on?"1":"0"; break;
                case "ultrawide": env["LARP_ULTRAWIDE"]=on?"1":"0"; break;
                case "vsync": env["LARP_VSYNC"]=on?"1":"0"; break;
                case "allowTearing": env["LARP_NO_TEARING"]=on?"0":"1"; break;
                case "asyncCompute": env["LARP_ASYNC_COMPUTE"]=on?"1":"0"; break;
                case "reflectionFix":
                    // An unset translator flag and a literal "1" are different
                    // cache keys. Original deliberately restores the unset key.
                    if(value=="original"){
                        env.Remove("LARP_PINGPONG_EXCHANGE");
                        env["BIGGOOSE_REFLECTIONS"]="original";
                    }else{
                        env.Remove("BIGGOOSE_REFLECTIONS");
                        env["LARP_PINGPONG_EXCHANGE"]="0";
                    }
                    break;
                case "shoreFix":
                    if(value=="safe")env["LARP_PROMOTE_BINDINGS"]="0";
                    else env.Remove("LARP_PROMOTE_BINDINGS");
                    break;
                case "urgentReads": env["BIGGOOSE_URGENT_READS"]=on?"1":"0"; break;
                case "lowMemory": env["BIGGOOSE_LOW_MEMORY"]=on?"1":"0"; break;
                case "shadowSync":
                    if(value=="serial"){
                        env["LARP_LIGHTING_SPLIT"]="0";
                        env["LARP_P11_SPLIT"]="0";
                    }else{
                        // Explicit parallel options must undo inherited serial overrides.
                        env.Remove("LARP_LIGHTING_SPLIT");
                        env.Remove("LARP_P11_SPLIT");
                        env.Remove("LARP_LIGHTING_SPLIT_3WAY");
                        if(value=="full")env["LARP_LIGHTING_3WAY_SYNC"]="full";
                        else env.Remove("LARP_LIGHTING_3WAY_SYNC");
                    }
                    break;
                case "motionGuard": env["LARP_FG_PAUSE_SPEED"]=value=="off"?"0":"10"; break;
                case "dlssPreset": env["LARP_DLSS_PRESET"]=value; break;
                case "mipBias": env["LARP_MIP_BIAS"]=value; break;
                case "audioTiming": env["LARP_AUDIO_TIMING"]=on?"1":"0"; break;
                case "gpuCrashDiagnostics":
                    // Even a value of 0 enables DRED. Remove it to turn it off.
                    if(value=="off")env.Remove("BIGGOOSE_WHITE_PROBE");
                    else env["BIGGOOSE_WHITE_PROBE"]="1";
                    if(value=="off") env.Remove("LARP_D3D12_DRED");
                    else env["LARP_D3D12_DRED"]=on?"1":"hw";
                    break;
                case "dsTriggers":
                case "dsHaptics":
                    // An explicit 1 would force PlayStation behavior on other pads.
                    string key=pair.Key=="dsTriggers"?"LARP_DS_TRIGGERS":"LARP_DS_HAPTICS";
                    if(on) env.Remove(key);
                    else env[key]="0";
                    break;
                case "dsTriggerStrength": env["LARP_DS_TRIGGER_STRENGTH"]=value; break;
                case "dsLightbar":
                    if(value=="dynamic") env.Remove("LARP_DS_LIGHTBAR");
                    else env["LARP_DS_LIGHTBAR"]=value;
                    break;
            }
        }
    }
}
