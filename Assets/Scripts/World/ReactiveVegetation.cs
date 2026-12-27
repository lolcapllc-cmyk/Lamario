using UnityEngine;

/// <summary>Springy transform response for hand-placed shrubs, ferns, flowers and other lightweight foliage.</summary>
[DisallowMultipleComponent]
public sealed class ReactiveVegetation : MonoBehaviour
{
    [Range(0f, 2f)] public float flexibility = 1f;
    [Min(1f)] public float recoverySpeed = 9f;

    Quaternion restRotation;
    bool captured;
    bool displaced;

    void OnEnable()
    {
        restRotation = transform.rotation;
        captured = true;
    }

    void LateUpdate()
    {
        if (!Application.isPlaying || !captured || LamarioTouch.Map != null) return;      // the shaders bend what is touched
        Vector3 bend = PhysicsInteractionField.EvaluateBend(transform.position, flexibility);
        bool pushed = bend.sqrMagnitude > 0.0001f;
        // Writing the rotation of hundreds of undisturbed plants every frame costs CPU for no visible result.
        if (!pushed && !displaced) return;
        Quaternion target = restRotation;
        if (pushed)
            target = Quaternion.FromToRotation(Vector3.up, (Vector3.up + bend).normalized) * restRotation;
        transform.rotation = Quaternion.Slerp(transform.rotation, target, 1f - Mathf.Exp(-recoverySpeed * Time.deltaTime));
        displaced = true;
        if (!pushed && Quaternion.Angle(transform.rotation, restRotation) < 0.05f)
        {
            transform.rotation = restRotation;
            displaced = false;
        }
    }
}
