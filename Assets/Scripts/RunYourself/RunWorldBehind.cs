using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// What the houses hide from the runner is not drawn (2026-12-30, Anders: "vi ska ju fortfarande bara rendera saker som visas på
// skärmen"). RunHides works it out from the house walls round the runner, on a thread of its own, each time the runner has moved a
// little; the copies (RunView), the pieces' meshes (here) and the people standing about (RunPeople) then ask it.
// Only what is drawn on the screen: the standing shadow maps (RunShade) hold the hidden things too, so no shadow goes.
public partial class RunWorld
{
    // One mesh of a piece
    class Part
    {
        public Piece piece;
        public Renderer renderer;
        public RunHides.Tops tops;
        public int i, j;                    // the square its middle is the corner of (RunHides.Cell)
        public float y;
        public bool behind;
    }

    class Look
    {
        public RunHides hides = new RunHides();
        public Vector3 eye;
        public Part[] parts;
        public bool[] behind = new bool[0];
    }

    const float LookAgain = 0.15f;          // metres the eyes move before it is worked out again
    readonly List<Part> parts = new List<Part>();
    bool partsNew, wallsNew;
    Part[] partList = new Part[0];
    float[][] wallList = new float[0][];
    Look looked = new Look(), looking = new Look();     // the one asked, and the one being worked out
    Task lookTask;
    bool looksHold;                         // looked can be asked
    bool lookChanged;                       // other walls are being worked out than before
    int lookWalls;                          // counts up when the walls have changed: the lists of copies are made again

    // A town's or a forest suburb's: elsewhere there is nothing to hide behind
    bool Houses => data != null && (data.town != null || data.suburbs != null);

    void NotePart(Piece p, Renderer r, RunHides.Tops tops, Vector3 at)
    {
        if (tops == null) return;
        parts.Add(new Part { piece = p, renderer = r, tops = tops, i = Mathf.RoundToInt(at.x / RunHides.Cell), j = Mathf.RoundToInt(at.z / RunHides.Cell), y = at.y });
        partsNew = true;
    }

    // Once a frame, before the copies are drawn
    void LookBehind()
    {
        if (!Houses) return;
        bool on = viewCamera != null && viewCamera.isActiveAndEnabled && !Tunnel(playerE, playerN).inside;
        Vector3 eye = on ? transform.InverseTransformPoint(viewCamera.transform.position) : Vector3.zero;
        if (lookTask != null && lookTask.IsCompleted)
        {
            if (lookTask.IsFaulted) Debug.LogWarning("RunWorld: " + lookTask.Exception?.GetBaseException().Message);
            else (looked, looking) = (looking, looked);
            bool good = !lookTask.IsFaulted;
            lookTask = null;
            if (lookChanged) lookWalls++;
            lookChanged = false;
            if (good) ShowParts(looked);
            else looked.parts = null;
        }
        // (further off than it is good for: a jump to another place, or a computer that lags badly)
        bool holds = on && looked.parts != null && (eye - looked.eye).sqrMagnitude < RunHides.Step * RunHides.Step && Mathf.Abs(eye.y - looked.eye.y) < RunHides.StepUp;
        if (looksHold && !holds)
        {
            foreach (Part p in parts) Behind(p, false);
            lookWalls++;
        }
        looksHold = holds;
        if (!on || lookTask != null) return;
        if (looked.parts != null && !partsNew && !wallsNew && (eye - looked.eye).sqrMagnitude < LookAgain * LookAgain) return;
        if (partsNew)
        {
            parts.RemoveAll(p => p.renderer == null);
            partList = parts.ToArray();
            partsNew = false;
        }
        if (wallsNew)
        {
            var all = new List<float[]>();
            foreach (Piece p in pieces.Values) if (p.ready && p.screens != null && p.screens.Length > 0) all.Add(p.screens);
            wallList = all.ToArray();
            wallsNew = false;
            lookChanged = true;
        }
        Look next = looking;
        float[][] walls = wallList;
        next.eye = eye;
        next.parts = partList;
        if (next.behind.Length < partList.Length) next.behind = new bool[partList.Length + 64];
        lookTask = Task.Run(() =>
        {
            next.hides.Begin(next.eye.x, next.eye.y, next.eye.z);
            foreach (float[] w in walls) next.hides.Add(w);
            next.hides.End();
            for (int k = 0; k < next.parts.Length; k++)
            {
                Part p = next.parts[k];
                next.behind[k] = next.hides.Hidden(p.tops, p.i, p.j, p.y);
            }
        });
    }

    // (without a standing shadow map Unity draws the shadows itself, and a mesh not drawn throws none)
    bool PartsHide => shade != null || look.shadows == 0 || night;

    void ShowParts(Look now)
    {
        bool hide = PartsHide;
        for (int k = 0; k < now.parts.Length; k++) Behind(now.parts[k], hide && now.behind[k]);
    }

    static void Behind(Part p, bool behind)
    {
        if (p.behind == behind) return;
        p.behind = behind;
        if (p.renderer != null) p.renderer.forceRenderingOff = behind || p.piece.hidden;
    }

    // A piece has come out from behind a hill: its parts behind houses stay away
    void KeepBehind(Piece piece)
    {
        foreach (Part p in parts) if (p.behind && p.piece == piece && p.renderer != null) p.renderer.forceRenderingOff = true;
    }

    // What the lists of copies made now may ask: they are kept while the eyes move a little on (RunView)
    RunHides CopiesHide
    {
        get
        {
            if (!looksHold) return null;
            Vector3 eye = transform.InverseTransformPoint(viewCamera.transform.position);
            float left = RunHides.Step - RunView.KeepMetres;
            return (eye - looked.eye).sqrMagnitude < left * left ? looked.hides : null;
        }
    }

    // Whether somebody standing there (in the scene's space) is behind a house
    bool PersonBehind(Vector3 feet)
    {
        if (!looksHold) return false;
        Vector3 at = transform.InverseTransformPoint(feet);
        return looked.hides.Hidden(at.x, at.y + 2.6f, at.z, 1.2f);
    }
}
