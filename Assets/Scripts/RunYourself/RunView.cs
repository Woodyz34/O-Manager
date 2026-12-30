using UnityEngine;

// What the runner's camera sees, for the copies drawn many at a time (RunTrees, RunThings), in the run world's own space
// (2026-12-22). Each copy is tested as an upright post: its own height and its own width. Before, a tree was tested as a
// ball of 14 metres and a street thing not at all, so half of the finest trees drawn were beside the picture.
//
// The lists of copies are kept while the camera has only moved or turned a little (Same); every test then lets in the
// copies that such a small step could bring into the picture (Slack). While running straight on, the thousands of trees
// are looked through some eight times a second and not in every frame.
public class RunView
{
    public const float KeepMetres = 0.45f;
    const float KeepDegrees = 1.3f;
    const float SlackPerMetre = 0.024f;     // a little over the sine of KeepDegrees

    readonly float[] planes = new float[24];
    readonly Plane[] frustum = new Plane[6];
    bool on;                                // false: everything counts as seen
    float eyeX, eyeZ;
    Vector3 lean;                           // where the shadow of something one metre high ends, on level ground

    RunHides hides;                         // what the houses hide (null: nothing does)

    Camera camera;
    Vector3 lastAt;
    Quaternion lastTurn;
    float lastFov, lastAspect, lastFar;
    long lastMark;
    bool lastOn;

    // True when the lists made last time still hold: the camera is nearly where it was and the pieces are the same
    // (mark: a number that changes whenever any piece's copies come, go or change level)
    public bool Same(Camera cam, long mark)
    {
        bool looking = cam != null && cam.isActiveAndEnabled;
        if (mark != lastMark || cam != camera || looking != lastOn) return false;
        if (!looking) return false;
        Transform t = cam.transform;
        // (up a step or in a jump one sees over a house sooner than past its corner)
        if (hides != null && Mathf.Abs(t.position.y - lastAt.y) > 0.2f) return false;
        return (t.position - lastAt).sqrMagnitude < KeepMetres * KeepMetres && Quaternion.Angle(t.rotation, lastTurn) < KeepDegrees
               && Mathf.Abs(cam.fieldOfView - lastFov) < Mathf.Min(0.2f, lastFov * 0.006f) && cam.aspect == lastAspect && cam.farClipPlane == lastFar;
    }

    // world: the run world, which the copies' places are counted in; sun: the way the sunlight goes
    public void Set(Camera cam, long mark, Transform world, Vector3 sun, RunHides behind = null)
    {
        hides = behind;
        camera = cam;
        lastMark = mark;
        on = lastOn = cam != null && cam.isActiveAndEnabled;
        if (!on) return;
        Transform t = cam.transform;
        lastAt = t.position;
        lastTurn = t.rotation;
        lastFov = cam.fieldOfView;
        lastAspect = cam.aspect;
        lastFar = cam.farClipPlane;
        GeometryUtility.CalculateFrustumPlanes(cam, frustum);
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = world.InverseTransformDirection(frustum[i].normal);
            planes[i * 4] = n.x; planes[i * 4 + 1] = n.y; planes[i * 4 + 2] = n.z;
            planes[i * 4 + 3] = frustum[i].GetDistanceToPoint(world.position);
        }
        Vector3 eye = world.InverseTransformPoint(lastAt);
        eyeX = eye.x;
        eyeZ = eye.z;
        Vector3 way = world.InverseTransformDirection(sun);
        float up = Mathf.Max(0.3f, -way.y);
        lean = new Vector3(way.x / up, 0f, way.z / up);
    }

    // How far off the lists may be, in metres, for a copy this far from the camera
    float Slack(float x, float z) => KeepMetres + SlackPerMetre * (Mathf.Abs(x - eyeX) + Mathf.Abs(z - eyeZ));

    // An upright post at (x, z) from height y0 to y1, r metres out from its middle: in the picture and not behind a house
    public bool Sees(float x, float y0, float y1, float z, float r)
    {
        if (!on) return true;
        float wide = r;
        r += Slack(x, z);
        for (int i = 0; i < 24; i += 4)
        {
            float ny = planes[i + 1];
            if (planes[i] * x + ny * (ny > 0f ? y1 : y0) + planes[i + 2] * z + planes[i + 3] < -r) return false;
        }
        return hides == null || !hides.Hidden(x, y1, z, wide);
    }

    // The same post, or its shadow on the ground
    public bool SeesShadow(float x, float y0, float y1, float z, float r)
    {
        if (!on) return true;
        r += Slack(x, z);
        float sx = lean.x * (y1 - y0), sz = lean.z * (y1 - y0);
        for (int i = 0; i < 24; i += 4)
        {
            float ny = planes[i + 1], along = planes[i] * sx + planes[i + 2] * sz;
            if (planes[i] * x + ny * (ny > 0f ? y1 : y0 - 2f) + planes[i + 2] * z + planes[i + 3] + (along > 0f ? along : 0f) < -r) return false;
        }
        return true;
    }
}
