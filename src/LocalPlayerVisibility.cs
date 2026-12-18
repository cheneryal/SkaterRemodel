using UnityEngine;
using System.Collections;

namespace SkaterMod
{
    public class LocalPlayerVisibility : MonoBehaviour
    {
        public void InitializeAndApply()
        {
            StartCoroutine(DelayedApplyVisibility());
        }

        private IEnumerator DelayedApplyVisibility()
        {
            yield return new WaitForSeconds(0.1f);
            ApplyVisibilityNow();
        }

        public void ApplyVisibilityNow()
        {
            ApplyPart("Left_Arm", SkaterModPlugin.Config.ShowFirstPersonArms);
            ApplyPart("Right_Arm", SkaterModPlugin.Config.ShowFirstPersonArms);

            ApplyPart("Left_Glove", SkaterModPlugin.Config.ShowFirstPersonGloves);
            ApplyPart("Right_Glove", SkaterModPlugin.Config.ShowFirstPersonGloves);

            bool showTorso = SkaterModPlugin.Config.ShowFirstPersonTorso;
            ApplyPart("Torso", showTorso);
            ApplyPart("Neck", showTorso);

            var backPlates = GetComponent<JerseyBackPlateConformer>();
            if (backPlates != null)
            {
                backPlates.ForceHidden = !showTorso;
            }

            var chestLogo = GetComponent<ChestLogoController>();

            bool showLegs = SkaterModPlugin.Config.ShowFirstPersonLegs;
            ApplyPart("Groin", showLegs);
            ApplyPart("Left_Leg", showLegs);
            ApplyPart("Right_Leg", showLegs);
            ApplyPart("Left_Skate", showLegs);
            ApplyPart("Right_Skate", showLegs);
            ApplyPart("Left_Skate_Blade", showLegs);
            ApplyPart("Right_Skate_Blade", showLegs);
        }

        private void ApplyPart(string partName, bool visible)
        {
            Transform part = FindChildRecursive(transform, partName);
            if (part == null) return;

            Renderer r = part.GetComponent<Renderer>();
            if (r == null) return;

            r.enabled = visible;
            if (visible && r is SkinnedMeshRenderer smr)
            {
                smr.updateWhenOffscreen = true;
            }
        }

        private Transform FindChildRecursive(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name) return child;
                Transform result = FindChildRecursive(child, name);
                if (result != null) return result;
            }
            return null;
        }
    }
}