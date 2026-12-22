using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEditor.Rendering;

// Keeps "Cascaded Shadows" off for desktop builds (Project Settings > Graphics > Tier Settings), so the 3D world's sun
// shadows are read straight from the shadow map (Resources/Shaders/TvShadow.cginc) and Unity does not draw everything
// in sight a second time only to find its depth (2026-12-22). The setting is saved in ProjectSettings/GraphicsSettings;
// this only puts it right when it is missing.
[InitializeOnLoad]
static class DirectSunShadows
{
    static DirectSunShadows()
    {
        EditorApplication.delayCall += Check;
    }

    static void Check()
    {
        // (Unity has moved these from BuildTargetGroup to NamedBuildTarget; whichever this version has is used)
        foreach (Type target in new[] { typeof(NamedBuildTarget), typeof(BuildTargetGroup) })
        {
            MethodInfo get = typeof(EditorGraphicsSettings).GetMethod("GetTierSettings", new[] { target, typeof(GraphicsTier) });
            MethodInfo set = typeof(EditorGraphicsSettings).GetMethod("SetTierSettings", new[] { target, typeof(GraphicsTier), typeof(TierSettings) });
            if (get == null || set == null) continue;
            object desktop = target == typeof(NamedBuildTarget) ? (object)NamedBuildTarget.Standalone : BuildTargetGroup.Standalone;
            foreach (GraphicsTier tier in new[] { GraphicsTier.Tier1, GraphicsTier.Tier2, GraphicsTier.Tier3 })
            {
                var s = (TierSettings)get.Invoke(null, new[] { desktop, (object)tier });
                if (!s.cascadedShadowMaps) continue;
                s.cascadedShadowMaps = false;
                set.Invoke(null, new[] { desktop, (object)tier, s });
                Debug.Log("Graphics tier " + tier + ": cascaded (screen space) shadows turned off, the 3D world reads its shadows directly");
            }
            return;
        }
    }
}
