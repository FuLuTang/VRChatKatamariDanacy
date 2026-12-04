using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRCKatamari.BallMotor;
using VRCKatamari.Hub;
using VRCKatamari.Versus;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The shared ledger of the versus round (VERSUS_MODE B4): the three ledger behaviours on the round object, the
    /// per-map tables the owner needs (every prop's growth, the bank zone markers), and the lit-zone beam under each
    /// zone marker with the switch that lights one of them. Built here, never at run time.
    /// </summary>
    internal static partial class VersusAssembler
    {
        public const string AnchorsName = "VersusAnchors";
        public const string BeamName = "VersusAnchorBeam";

        // The ledger takes its size model from the ball motor (the same global cap and ratios the motor derives sizes with).
        private static void AssembleLedger(VersusLayout layout, VersusMatch match, VersusLocalFlow flow,
            LevelSwitchHost levelSwitch, List<MapSource> maps, List<int> hubIndices, Transform round,
            HubAssembler.Counters c, List<string> lines)
        {
            var switchSo = new SerializedObject(levelSwitch);
            KatamariBallMotor motor = ObjectField(switchSo, "motor") as KatamariBallMotor;
            if (motor == null)
            {
                c.Problems.Add("versus ledger: the level switch has no motor to take the size model from");
                return;
            }
            var motorSo = new SerializedObject(motor);
            float collisionRatio = FloatField(motorSo, "collisionToCoreRadiusRatio", 1f);
            float semanticRatio = FloatField(motorSo, "semanticDiameterPerCoreDiameter", 1f);

            Object[] pickups = MapPickupHosts(levelSwitch, hubIndices, c, "versus ledger");

            // ---- the per-map tables: the first row of every map in one growth column, the zone markers ----
            var rowStarts = new int[maps.Count + 1];
            var growth = new List<long>();
            var markers = new Object[maps.Count * VersusAnchorMath.AnchorCount];
            int zonesTotal = 0;
            int zeroGain = 0;
            for (int i = 0; i < maps.Count; i++)
            {
                rowStarts[i] = growth.Count;
                var host = pickups[i] as VRCKatamari.Pickup.PickupFieldHost;
                if (host == null)
                {
                    c.Problems.Add("versus ledger: map '" + maps[i].LevelId + "' has no pickup host; its props cannot be priced");
                }
                else
                {
                    var hostSo = new SerializedObject(host);
                    SerializedProperty transforms = hostSo.FindProperty("propTransforms");
                    SerializedProperty ids = hostSo.FindProperty("itemIds");
                    SerializedProperty column = hostSo.FindProperty("propGrowthMm3");
                    int rows = transforms == null ? 0 : transforms.arraySize;
                    if (ids != null && ids.arraySize < rows) rows = ids.arraySize;
                    if (rows > VersusLedgerMath.MaxRows)
                        c.Problems.Add("versus ledger: map '" + maps[i].LevelId + "' has " + rows + " props; the ledger table holds "
                            + VersusLedgerMath.MaxRows);
                    for (int row = 0; row < rows; row++)
                    {
                        long gain = column != null && row < column.arraySize ? column.GetArrayElementAtIndex(row).longValue : 0L;
                        if (gain <= 0L) zeroGain++;
                        growth.Add(gain);
                    }
                }
                for (int z = 0; z < VersusAnchorMath.AnchorCount; z++)
                {
                    Transform marker = FindVersusAnchor(maps[i].Shell, z);
                    markers[i * VersusAnchorMath.AnchorCount + z] = marker;
                    if (marker != null) zonesTotal++;
                }
            }
            rowStarts[maps.Count] = growth.Count;

            // ---- the behaviours on the round object ----
            VersusLedger ledger = round.GetComponent<VersusLedger>();
            if (ledger == null) ledger = HubAssembler.AddUdon<VersusLedger>(round.gameObject, c);
            VersusLedgerSnapshot snapshot = round.GetComponent<VersusLedgerSnapshot>();
            if (snapshot == null) snapshot = HubAssembler.AddUdon<VersusLedgerSnapshot>(round.gameObject, c);
            VersusLedgerClient client = round.GetComponent<VersusLedgerClient>();
            if (client == null) client = HubAssembler.AddUdon<VersusLedgerClient>(round.gameObject, c);
            if (ledger == null || snapshot == null || client == null) return;

            VersusLayout.LedgerSpec spec = layout.Ledger;
            var ledgerSo = new SerializedObject(ledger);
            HubAssembler.SetObject(ledgerSo, "match", match, c);
            HubAssembler.SetObject(ledgerSo, "snapshot", snapshot, c);
            HubAssembler.SetIntArray(ledgerSo, "mapRowStart", rowStarts, c);
            HubAssembler.SetLongArray(ledgerSo, "rowGainMm3", growth.ToArray(), c);
            HubAssembler.SetObjectArray(ledgerSo, "anchorMarkers", markers, c);
            HubAssembler.SetFloat(ledgerSo, "maxBallDiameterM", KatamariBallMotor.GlobalMaxBallDiameterM, c);
            HubAssembler.SetFloat(ledgerSo, "collisionToCoreRadiusRatio", collisionRatio, c);
            HubAssembler.SetFloat(ledgerSo, "semanticDiameterPerCoreDiameter", semanticRatio, c);
            HubAssembler.SetFloat(ledgerSo, "serializeMinSeconds", spec.SerializeMinSeconds, c);
            HubAssembler.SetFloat(ledgerSo, "snapshotSeconds", spec.SnapshotSeconds, c);
            HubAssembler.SetInt(ledgerSo, "snapshotEveryCommits", spec.SnapshotEveryCommits, c);
            HubAssembler.SetFloat(ledgerSo, "hopGraceSeconds", spec.HopGraceSeconds, c);
            HubAssembler.SetFloat(ledgerSo, "hopToleranceSeconds", spec.HopToleranceSeconds, c);
            HubAssembler.SetFloat(ledgerSo, "logIntervalSeconds", spec.LogIntervalSeconds, c);
            ledgerSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(ledger);

            var snapshotSo = new SerializedObject(snapshot);
            HubAssembler.SetObject(snapshotSo, "ledger", ledger, c);
            snapshotSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(snapshot);

            var clientSo = new SerializedObject(client);
            HubAssembler.SetObject(clientSo, "ledger", ledger, c);
            HubAssembler.SetObject(clientSo, "match", match, c);
            HubAssembler.SetObject(clientSo, "flow", flow, c);
            HubAssembler.SetObject(clientSo, "motor", motor, c);
            HubAssembler.SetObjectArray(clientSo, "mapPickupHosts", pickups, c);
            HubAssembler.SetFloat(clientSo, "claimBatchSeconds", spec.ClaimBatchSeconds, c);
            HubAssembler.SetFloat(clientSo, "resendSeconds", spec.ResendSeconds, c);
            HubAssembler.SetFloat(clientSo, "anchorRadiusM", spec.AnchorRadiusM, c);
            HubAssembler.SetFloat(clientSo, "anchorHeightM", spec.AnchorHeightM, c);
            HubAssembler.SetFloat(clientSo, "logIntervalSeconds", spec.LogIntervalSeconds, c);
            clientSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(client);

            // The arbiter reads the live scores and the bonus numbers from the ledger.
            var matchSo = new SerializedObject(match);
            HubAssembler.SetObject(matchSo, "ledger", ledger, c);
            matchSo.ApplyModifiedPropertiesWithoutUndo();

            // ---- the lit-zone beams and their switch ----
            var beams = new Object[markers.Length];
            Material column2 = null;
            Material ringMaterial = null;
            for (int i = 0; i < markers.Length; i++)
            {
                var marker = markers[i] as Transform;
                if (marker == null) continue;
                if (column2 == null)
                {
                    column2 = BeamMaterial("VersusBeamColumn", spec.BeamColor, spec.BeamAlpha);
                    ringMaterial = BeamMaterial("VersusBeamRing", spec.BeamColor, Mathf.Min(1f, spec.BeamAlpha * 2.5f));
                    if (column2 == null || ringMaterial == null)
                    {
                        c.Problems.Add("versus ledger: no shader for the beam (Sprites/Default)");
                        break;
                    }
                }
                beams[i] = BuildBeam(marker, spec, column2, ringMaterial, c);
            }

            Transform anchors = HubAssembler.EnsureChild(null, AnchorsName, c);
            anchors.position = Vector3.zero;
            anchors.rotation = Quaternion.identity;
            anchors.localScale = Vector3.one;
            VersusAnchorBeams switcher = anchors.GetComponent<VersusAnchorBeams>();
            if (switcher == null) switcher = HubAssembler.AddUdon<VersusAnchorBeams>(anchors.gameObject, c);
            if (switcher == null) return;
            var switcherSo = new SerializedObject(switcher);
            HubAssembler.SetObject(switcherSo, "ledger", ledger, c);
            HubAssembler.SetObject(switcherSo, "match", match, c);
            HubAssembler.SetObjectArray(switcherSo, "beams", beams, c);
            switcherSo.ApplyModifiedPropertiesWithoutUndo();
            c.Proxies.Add(switcher);

            lines.Add("versus: ledger on " + RoundName + " (VersusLedger + VersusLedgerSnapshot + VersusLedgerClient), maps="
                + maps.Count + ", prop rows=" + growth.Count + " (" + zeroGain + " without a growth value), zones=" + zonesTotal
                + " (beams " + CountNonNull(beams) + "), size model cap=" + KatamariBallMotor.GlobalMaxBallDiameterM
                + " m ratios " + collisionRatio + "/" + semanticRatio + ", sync: ledger rows+ring+swallows ~420 B, snapshot "
                + VersusLedgerMath.PackedLength(VersusLedgerMath.MaxRows) + " B");
        }

        private static float FloatField(SerializedObject so, string field, float fallback)
        {
            SerializedProperty property = so.FindProperty(field);
            return property == null || !(property.floatValue > 0f) ? fallback : property.floatValue;
        }

        private static Transform FindVersusAnchor(Transform shell, int index)
        {
            string name = VersusSpawnMath.AnchorMarkerName(index);
            if (shell == null || name == null) return null;
            Transform[] all = shell.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].name, name, System.StringComparison.Ordinal)) return all[i];
            }
            return null;
        }

        private static Material BeamMaterial(string name, Color color, float alpha)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;
            var material = new Material(shader) { name = name };
            material.color = new Color(color.r, color.g, color.b, alpha);
            return material;
        }

        // The beam: a translucent column as wide as the zone and a flat ring on the ground at its edge. Switched off; the
        // switch lights the lit zone's. No collider, no shadow.
        private static GameObject BuildBeam(Transform marker, VersusLayout.LedgerSpec spec, Material column,
            Material ring, HubAssembler.Counters c)
        {
            Transform old = marker.Find(BeamName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            Transform beam = HubAssembler.EnsureChild(marker, BeamName, c);
            beam.localPosition = Vector3.zero;
            beam.localRotation = Quaternion.identity;
            beam.localScale = Vector3.one;

            // The marker may carry a scale; the beam is sized in world metres.
            Vector3 lossy = marker.lossyScale;
            float inverse = lossy.x > 1e-4f ? 1f / lossy.x : 1f;

            GameObject cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cylinder.name = "Column";
            Object.DestroyImmediate(cylinder.GetComponent<Collider>());
            Undo.RegisterCreatedObjectUndo(cylinder, "Create beam column");
            cylinder.transform.SetParent(beam, false);
            // A Unity cylinder is 2 m tall and 1 m across at scale 1.
            cylinder.transform.localScale = new Vector3(spec.AnchorRadiusM * 2f * inverse, spec.BeamHeightM * 0.5f * inverse,
                spec.AnchorRadiusM * 2f * inverse);
            cylinder.transform.localPosition = new Vector3(0f, spec.BeamHeightM * 0.5f * inverse, 0f);
            SetBeamRenderer(cylinder.GetComponent<MeshRenderer>(), column);
            c.Created++;

            var ringObject = new GameObject("Ring");
            Undo.RegisterCreatedObjectUndo(ringObject, "Create beam ring");
            ringObject.transform.SetParent(beam, false);
            ringObject.transform.localPosition = new Vector3(0f, 0.03f * inverse, 0f);
            ringObject.transform.localScale = Vector3.one * inverse;
            ringObject.AddComponent<MeshFilter>().sharedMesh = BuildRingMesh(spec.AnchorRadiusM, spec.AnchorRadiusM - spec.RingWidthM, 48);
            SetBeamRenderer(ringObject.AddComponent<MeshRenderer>(), ring);
            c.Created++;

            beam.gameObject.SetActive(false);
            return beam.gameObject;
        }

        private static void SetBeamRenderer(MeshRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        // A flat ring facing up (Sprites/Default does not cull, so one side is enough).
        private static Mesh BuildRingMesh(float outerRadius, float innerRadius, int segments)
        {
            var vertices = new Vector3[segments * 2];
            var triangles = new int[segments * 6];
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                vertices[i * 2] = new Vector3(cos * outerRadius, 0f, sin * outerRadius);
                vertices[i * 2 + 1] = new Vector3(cos * innerRadius, 0f, sin * innerRadius);
                int next = (i + 1) % segments;
                int at = i * 6;
                triangles[at] = i * 2;
                triangles[at + 1] = next * 2;
                triangles[at + 2] = i * 2 + 1;
                triangles[at + 3] = i * 2 + 1;
                triangles[at + 4] = next * 2;
                triangles[at + 5] = next * 2 + 1;
            }
            var mesh = new Mesh { name = "VersusZoneRing", vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Checks the ledger's Udon variables and its shape after CopyProxyToUdon.</summary>
        private static void VerifyLedger(VersusMatch match, HubAssembler.Counters c)
        {
            // Inactive objects too: FindObjectsOfType(true).
            VersusLedger[] ledgers = Object.FindObjectsOfType<VersusLedger>(true);
            VersusLedgerSnapshot[] snapshots = Object.FindObjectsOfType<VersusLedgerSnapshot>(true);
            VersusLedgerClient[] clients = Object.FindObjectsOfType<VersusLedgerClient>(true);
            VersusAnchorBeams[] switches = Object.FindObjectsOfType<VersusAnchorBeams>(true);
            if (ledgers.Length != 1 || snapshots.Length != 1 || clients.Length != 1 || switches.Length != 1)
            {
                c.Problems.Add("versus: expected one ledger, snapshot, ledger client and beam switch, found " + ledgers.Length
                    + ", " + snapshots.Length + ", " + clients.Length + ", " + switches.Length);
                return;
            }
            HubAssembler.VerifyTable(ledgers[0], new[]
            {
                "match", "snapshot", "mapRowStart", "rowGainMm3", "anchorMarkers", "maxBallDiameterM",
                "collisionToCoreRadiusRatio", "semanticDiameterPerCoreDiameter", "serializeMinSeconds", "snapshotSeconds",
                "snapshotEveryCommits", "hopGraceSeconds", "hopToleranceSeconds", "logIntervalSeconds"
                // The synced rows and the ring are private run-time state: not checked here.
            }, c);
            HubAssembler.VerifyTable(snapshots[0], new[] { "ledger" }, c);
            HubAssembler.VerifyTable(clients[0], new[]
            {
                "ledger", "match", "flow", "motor", "mapPickupHosts", "claimBatchSeconds", "resendSeconds", "anchorRadiusM",
                "anchorHeightM", "logIntervalSeconds"
            }, c);
            HubAssembler.VerifyTable(switches[0], new[] { "ledger", "match", "beams", "checkSeconds" }, c);

            // The tables must agree with each other: the growth column ends where the last map's rows end.
            var ledgerSo = new SerializedObject(ledgers[0]);
            SerializedProperty starts = ledgerSo.FindProperty("mapRowStart");
            SerializedProperty gains = ledgerSo.FindProperty("rowGainMm3");
            SerializedProperty zones = ledgerSo.FindProperty("anchorMarkers");
            if (starts == null || gains == null || zones == null || starts.arraySize < 2)
                c.Problems.Add("versus: the ledger's per-map tables are missing");
            else if (starts.GetArrayElementAtIndex(starts.arraySize - 1).intValue != gains.arraySize)
                c.Problems.Add("versus: the ledger's growth column has " + gains.arraySize + " rows but the map table ends at "
                    + starts.GetArrayElementAtIndex(starts.arraySize - 1).intValue);
            else if (zones.arraySize != (starts.arraySize - 1) * VersusAnchorMath.AnchorCount)
                c.Problems.Add("versus: the ledger's zone table has " + zones.arraySize + " entries for " + (starts.arraySize - 1) + " maps");

            // Every zone marker of a versus map has its beam (inactive ones count).
            int markers = 0;
            int beams = 0;
            Transform[] all = Object.FindObjectsOfType<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                int index;
                if (VersusSpawnMath.TryParseAnchorMarkerName(all[i].name, out index)) markers++;
                if (all[i].name == BeamName) beams++;
            }
            if (markers != beams)
                c.Problems.Add("versus: " + markers + " bank zone markers but " + beams + " beams (re-run the assembly)");
            else if (markers == 0)
                c.Notes.Add("versus: no bank zone marker in the scene; nothing can be banked (re-run the placement import)");
        }
    }
}
