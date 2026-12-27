using UnityEngine;

/// <summary>
/// Two feet for a walker that has no model yet: each stands still on the ground while the body passes over it, then swings forward
/// to where the next step will land. Goes away by itself when a model with LamarioFoot on its bones stands here.
/// </summary>
[DisallowMultipleComponent]
public sealed class LamarioGait : MonoBehaviour
{
    public float hip = 0.11f;

    readonly LamarioFoot[] feet = new LamarioFoot[2];
    readonly Vector3[] from = new Vector3[2], at = new Vector3[2];
    readonly Quaternion[] turn = new Quaternion[2];
    CharacterController controller;
    Vector3 last, pace;
    float phase;
    int swinging = -1;

    void Start()
    {
        foreach (var f in GetComponentsInChildren<LamarioFoot>(true)) { Destroy(this); return; }
        controller = GetComponent<CharacterController>();
        for (int i = 0; i < 2; i++)
        {
            var go = new GameObject(i == 0 ? "Left Foot" : "Right Foot");
            go.transform.SetParent(transform, false);
            at[i] = from[i] = Under(Beside(i)); turn[i] = Facing();
            go.transform.SetPositionAndRotation(at[i], turn[i]);
            feet[i] = go.AddComponent<LamarioFoot>();
        }
        last = transform.position;
    }

    Quaternion Facing() { return Quaternion.Euler(0f, transform.eulerAngles.y, 0f); }
    Vector3 Beside(int i) { return transform.position + Facing() * new Vector3(i == 0 ? -hip : hip, 0f, 0f); }

    static readonly RaycastHit[] hits = new RaycastHit[16];

    // The highest thing under the foot that would carry a person: ground, rock, a log. Loose stones and twigs are stepped through.
    Vector3 Under(Vector3 p)
    {
        float best = GroundSurface.Sample(p.x, p.z, out _);
        int n = Physics.RaycastNonAlloc(new Vector3(p.x, transform.position.y + 0.75f, p.z), Vector3.down, hits, 2.2f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c == controller || c.GetComponentInParent<LamarioFoot>() != null) continue;
            if (c.attachedRigidbody != null && (c.attachedRigidbody.mass < 25f || c.name.EndsWith("(sole)"))) continue;
            best = Mathf.Max(best, hits[i].point.y);
        }
        return new Vector3(p.x, best, p.z);
    }

    void FixedUpdate()
    {
        if (feet[0] == null) return;
        float dt = Time.fixedDeltaTime;
        var moved = transform.position - last; last = transform.position;
        if (moved.sqrMagnitude > 4f)
        {
            for (int i = 0; i < 2; i++) { at[i] = from[i] = Under(Beside(i)); turn[i] = Facing(); feet[i].transform.SetPositionAndRotation(at[i], turn[i]); }
            swinging = -1; pace = Vector3.zero; return;
        }
        moved.y = 0f;
        pace = Vector3.Lerp(pace, moved / dt, 1f - Mathf.Exp(-12f * dt));
        float speed = pace.magnitude;
        bool air = controller != null && !controller.isGrounded && transform.position.y - GroundSurface.Sample(transform.position.x, transform.position.z, out _) > 0.45f;
        float stride = Mathf.Lerp(0.45f, 1.15f, Mathf.InverseLerp(0.5f, 6f, speed)), time = Mathf.Clamp(stride / Mathf.Max(speed, 0.6f), 0.16f, 0.6f);      // one step
        if (swinging < 0)
        {
            // The foot that has fallen furthest behind goes next.
            int next = -1; float worst = speed > 0.2f ? 0.18f : 0.10f;
            for (int i = 0; i < 2; i++)
            {
                var d = Beside(i) - at[i]; d.y = 0f;
                float off = d.magnitude + (Quaternion.Angle(turn[i], Facing()) > 35f ? 0.2f : 0f);
                if (off > worst) { worst = off; next = i; }
            }
            if (next >= 0) { swinging = next; phase = 0f; from[next] = at[next]; }
        }
        for (int i = 0; i < 2; i++)
        {
            if (i == swinging)
            {
                phase = Mathf.Min(1f, phase + dt / time);
                float s = phase * phase * (3f - 2f * phase);
                var goal = Under(Beside(i) + Vector3.ClampMagnitude(pace * (time * (1f - phase) + stride * 0.42f / Mathf.Max(speed, 0.6f)), 1.1f));
                at[i] = Vector3.Lerp(from[i], goal, s);
                float lift = Mathf.Sin(phase * Mathf.PI) * Mathf.Lerp(0.05f, 0.16f, Mathf.InverseLerp(0.5f, 6f, speed));
                turn[i] = Quaternion.Slerp(turn[i], Facing(), s) ;
                feet[i].transform.SetPositionAndRotation(at[i] + Vector3.up * lift, turn[i] * Quaternion.Euler(Mathf.Sin(phase * Mathf.PI * 2f) * 18f * Mathf.Clamp01(speed), 0f, 0f));
                if (phase >= 1f) { at[i] = goal; from[i] = goal; swinging = -1; }
            }
            else feet[i].transform.SetPositionAndRotation(air ? Beside(i) + Vector3.up * 0.06f : at[i], turn[i]);
            if (air) at[i] = from[i] = Beside(i);
        }
    }
}
