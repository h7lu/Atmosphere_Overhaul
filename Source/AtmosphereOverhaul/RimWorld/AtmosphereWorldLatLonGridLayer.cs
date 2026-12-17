using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld.Planet;

namespace AtmosphereOverhaul.RimWorld
{
    public sealed class AtmosphereWorldLatLonGridLayer : WorldDrawLayer
    {
        private const float RadiusFactor = 1.0005f;
        private const float WidthFactor = 0.00055f;
        private const int RenderQueue = 3990;
        private const int CircleSegments = 192;
        private const int MeridianSegments = 96;

        private static readonly float[] SolidLatitudes =
        {
            0f, 15f, 30f, 45f, 60f, 75f, -15f, -30f, -45f, -60f, -75f
        };

        private static readonly float[] DashedLatitudes =
        {
            23.5f, -23.5f, 66.5f, -66.5f
        };

        private Material gridMaterial;
        private Mesh dynamicMesh;
        private readonly List<Vector3> dynamicVerts = new List<Vector3>(24000);
        private readonly List<int> dynamicTris = new List<int>(36000);
        private readonly List<Color32> dynamicColors = new List<Color32>(24000);

        public override bool Visible
        {
            get
            {
                return base.Visible && AtmosphereOverlaySettings.ShowGlobalLatLonGridOverlay;
            }
        }

        public override IEnumerable Regenerate()
        {
            foreach (object item in base.Regenerate())
            {
                yield return item;
            }
        }

        public override void Render()
        {
            if (!Visible)
            {
                return;
            }

            BuildDynamicGridMesh();
            if (dynamicMesh != null && dynamicVerts.Count > 0)
            {
                Graphics.DrawMesh(dynamicMesh, planetLayer.Origin, Quaternion.identity, GridMaterial(), WorldCameraManager.WorldLayer);
            }
        }

        private void BuildDynamicGridMesh()
        {
            if (dynamicMesh == null)
            {
                dynamicMesh = new Mesh
                {
                    name = "AtmosphereOverhaul_LatLonGrid_Dynamic"
                };
                dynamicMesh.MarkDynamic();
            }

            dynamicVerts.Clear();
            dynamicTris.Clear();
            dynamicColors.Clear();

            float radius = planetLayer.Radius * RadiusFactor;
            float width = planetLayer.Radius * WidthFactor;
            Color32 color = Color.white;
            Vector3 cameraNormal = (Find.WorldCameraDriver.CameraPosition - planetLayer.Origin).normalized;

            for (int longitudeIndex = 0; longitudeIndex < 24; longitudeIndex++)
            {
                float longitude = longitudeIndex * 15f;
                AddLongitudeLine(longitude, radius, width, color, cameraNormal);
            }

            for (int i = 0; i < SolidLatitudes.Length; i++)
            {
                AddLatitudeCircle(SolidLatitudes[i], radius, width, color, false, cameraNormal);
            }

            for (int i = 0; i < DashedLatitudes.Length; i++)
            {
                AddLatitudeCircle(DashedLatitudes[i], radius, width, color, true, cameraNormal);
            }

            dynamicMesh.Clear();
            dynamicMesh.SetVertices(dynamicVerts);
            dynamicMesh.SetColors(dynamicColors);
            dynamicMesh.SetTriangles(dynamicTris, 0);
            dynamicMesh.RecalculateBounds();
        }

        private Material GridMaterial()
        {
            if (gridMaterial == null)
            {
                gridMaterial = new Material(WorldMaterials.VertexColorTransparent)
                {
                    name = "AtmosphereOverhaul_LatLonGrid_VertexColor",
                    color = Color.white,
                    renderQueue = RenderQueue
                };
            }

            return gridMaterial;
        }

        private void AddLongitudeLine(float longitudeDegrees, float radius, float width, Color32 color, Vector3 cameraNormal)
        {
            for (int i = 0; i < MeridianSegments; i++)
            {
                float latitudeA = Mathf.Lerp(-90f, 90f, i / (float)MeridianSegments);
                float latitudeB = Mathf.Lerp(-90f, 90f, (i + 1) / (float)MeridianSegments);
                AddVisibleSurfaceSegment(SphericalPoint(latitudeA, longitudeDegrees), SphericalPoint(latitudeB, longitudeDegrees), radius, width, color, cameraNormal);
            }
        }

        private void AddLatitudeCircle(float latitudeDegrees, float radius, float width, Color32 color, bool dashed, Vector3 cameraNormal)
        {
            for (int i = 0; i < CircleSegments; i++)
            {
                if (dashed && i % 8 >= 4)
                {
                    continue;
                }

                float longitudeA = Mathf.Lerp(-180f, 180f, i / (float)CircleSegments);
                float longitudeB = Mathf.Lerp(-180f, 180f, (i + 1) / (float)CircleSegments);
                AddVisibleSurfaceSegment(SphericalPoint(latitudeDegrees, longitudeA), SphericalPoint(latitudeDegrees, longitudeB), radius, width, color, cameraNormal);
            }
        }

        private void AddVisibleSurfaceSegment(Vector3 fromNormal, Vector3 toNormal, float radius, float width, Color32 color, Vector3 cameraNormal)
        {
            Vector3 midpointNormal = (fromNormal + toNormal).normalized;
            if (Vector3.Dot(midpointNormal, cameraNormal) <= 0.025f)
            {
                return;
            }

            Vector3 from = fromNormal * radius;
            Vector3 to = toNormal * radius;
            Vector3 tangent = to - from;
            if (tangent.sqrMagnitude < 0.000001f)
            {
                return;
            }

            tangent.Normalize();
            Vector3 radial = (fromNormal + toNormal).normalized;
            Vector3 side = Vector3.Cross(radial, tangent);
            if (side.sqrMagnitude < 0.000001f)
            {
                side = Vector3.Cross(fromNormal, Vector3.right);
                if (side.sqrMagnitude < 0.000001f)
                {
                    side = Vector3.Cross(fromNormal, Vector3.forward);
                }
            }

            side.Normalize();
            side *= width;

            int startIndex = dynamicVerts.Count;
            dynamicVerts.Add(from - side);
            dynamicVerts.Add(from + side);
            dynamicVerts.Add(to + side);
            dynamicVerts.Add(to - side);
            dynamicColors.Add(color);
            dynamicColors.Add(color);
            dynamicColors.Add(color);
            dynamicColors.Add(color);

            dynamicTris.Add(startIndex);
            dynamicTris.Add(startIndex + 1);
            dynamicTris.Add(startIndex + 2);
            dynamicTris.Add(startIndex);
            dynamicTris.Add(startIndex + 2);
            dynamicTris.Add(startIndex + 3);
            dynamicTris.Add(startIndex + 2);
            dynamicTris.Add(startIndex + 1);
            dynamicTris.Add(startIndex);
            dynamicTris.Add(startIndex + 3);
            dynamicTris.Add(startIndex + 2);
            dynamicTris.Add(startIndex);
        }

        private static Vector3 SphericalPoint(float latitudeDegrees, float longitudeDegrees)
        {
            float latitude = latitudeDegrees * Mathf.Deg2Rad;
            float longitude = longitudeDegrees * Mathf.Deg2Rad;
            float cosLat = Mathf.Cos(latitude);
            return new Vector3(
                Mathf.Sin(longitude) * cosLat,
                Mathf.Sin(latitude),
                -Mathf.Cos(longitude) * cosLat).normalized;
        }
    }
}
