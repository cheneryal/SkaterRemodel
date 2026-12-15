using UnityEngine;
using System.Collections.Generic;

namespace SkaterMod
{
    internal class SkinToneSync : MonoBehaviour
    {
        private SkaterModMarker _marker;
        private Renderer _vanillaHeadRenderer;
        private Color _lastColor = Color.clear;
        private MaterialPropertyBlock _propBlock;
        private readonly List<Material> _skinMaterials = new List<Material>();
        private static readonly Color DefaultNeckColor = new Color(183f / 255f, 143f / 255f, 112f / 255f);

        public void Initialize(SkaterModMarker marker, Renderer vanillaHead)
        {
            _marker = marker;
            _vanillaHeadRenderer = vanillaHead;
            _propBlock = new MaterialPropertyBlock();
            CacheSkinMaterials();
        }

        public void ForceRefresh()
        {
            CacheSkinMaterials();
            _lastColor = Color.clear;
        }

        private void CacheSkinMaterials()
        {
            _skinMaterials.Clear();
            if (_marker == null) return;

            foreach (Renderer r in _marker.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponentInParent<PlayerHead>(true) != null) continue;
                foreach (Material m in r.materials)
                {
                    if (m != null && m.name.StartsWith("Mat_Skin"))
                    {
                        _skinMaterials.Add(m);
                    }
                }
            }
        }

        void Update()
        {
            if (_marker == null || _vanillaHeadRenderer == null || _skinMaterials.Count == 0) return;

            Color headTint = Color.white;
            if (_vanillaHeadRenderer.HasPropertyBlock())
            {
                _vanillaHeadRenderer.GetPropertyBlock(_propBlock);
                if (_propBlock.HasColor("_BaseColor")) headTint = _propBlock.GetColor("_BaseColor");
                else if (_propBlock.HasColor("_Color")) headTint = _propBlock.GetColor("_Color");
                else if (_vanillaHeadRenderer.material != null) headTint = _vanillaHeadRenderer.material.color;
            }
            else if (_vanillaHeadRenderer.material != null)
            {
                headTint = _vanillaHeadRenderer.material.color;
            }

            headTint.a = 1f;
            if (headTint == _lastColor) return;
            _lastColor = headTint;

            // If vanilla head uses pure white default, apply default neck tone; otherwise match head tint
            Color targetNeck = (headTint == Color.white)
                ? DefaultNeckColor
                : (new Color(0.58f, 0.58f, 0.58f, 1f) * headTint);
            targetNeck.a = 1f;

            foreach (Material mat in _skinMaterials)
            {
                if (mat == null) continue;
                mat.color = targetNeck;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", targetNeck);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", targetNeck);
            }
        }
    }
}