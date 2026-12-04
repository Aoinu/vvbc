using System;
using UnityEditor;
using UnityEngine;
using VRC.Udon;
using VRC.Udon.Common;

// Samples a root-motion state once so a late client can jump into the clip without any runtime
// correction: the batting pitcher's "Pitching" state and the automatic knock's batter swing. Uses
// the selected Behaviour's own Animator in Edit Mode.
public static class PitcherRootMotionBaker
{
    private const string MenuPath = "Tools/VVBC/Pitcher/Bake Root Motion";
    private const string KnockMenuPath = "Tools/VVBC/Knock/Bake Batter Root Motion";

    [MenuItem(MenuPath, true)]
    [MenuItem(KnockMenuPath, true)]
    private static bool CanBake()
    {
        return Selection.activeGameObject != null && Selection.activeGameObject.GetComponent<UdonBehaviour>() != null;
    }

    [MenuItem(MenuPath)]
    private static void Bake()
    {
        UdonBehaviour behaviour = Selection.activeGameObject.GetComponent<UdonBehaviour>();
        if (behaviour == null || behaviour.programSource == null || behaviour.programSource.name != "BattingPitcherBehaviour" ||
            !behaviour.publicVariables.TryGetVariableValue("animator", out Animator animator) || animator == null)
        {
            Debug.LogError("Select a BattingPitcherBehaviour with an Animator.");
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Bake outside Play Mode."); return; }
        float step = 0.1f;
        if (behaviour.publicVariables.TryGetVariableValue("rootMotionStep", out float configured) && configured > 0f) step = configured;
        AnimationClip clip = FindClip(animator, "Pitching");
        if (clip == null) { Debug.LogError("The Animator has no 'Pitching' clip."); return; }

        // The pitcher is never moved at runtime: the samples are its absolute local poses.
        Sample(animator, "Pitching", clip.length, step, false, out Vector3[] positions, out Quaternion[] rotations);
        Undo.RecordObject(behaviour, "Bake pitcher root motion");
        Set(behaviour, "rootMotionPositions", positions);
        Set(behaviour, "rootMotionRotations", rotations);
        Set(behaviour, "rootMotionStep", step);
        Set(behaviour, "motionSeconds", clip.length);
        PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
        EditorUtility.SetDirty(behaviour);
        Debug.Log("Baked " + positions.Length + " root motion samples over " + clip.length + " s.");
    }

    [MenuItem(KnockMenuPath)]
    private static void BakeKnock()
    {
        UdonBehaviour behaviour = Selection.activeGameObject.GetComponent<UdonBehaviour>();
        if (behaviour == null || behaviour.programSource == null || behaviour.programSource.name != "AutomaticKnockBehaviour" ||
            !behaviour.publicVariables.TryGetVariableValue("batterAnimator", out Animator animator) || animator == null)
        {
            Debug.LogError("Select an AutomaticKnockBehaviour with a batterAnimator.");
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Bake outside Play Mode."); return; }
        string state = "Swing";
        if (behaviour.publicVariables.TryGetVariableValue("swingState", out string configuredState) && !string.IsNullOrEmpty(configuredState))
            state = configuredState;
        float step = 0.1f;
        if (behaviour.publicVariables.TryGetVariableValue("rootMotionStep", out float configured) && configured > 0f) step = configured;
        AnimationClip clip = FindClip(animator, state);
        if (clip == null) { Debug.LogError("The batter Animator has no '" + state + "' clip."); return; }

        // The knock places its batter at Start: the samples are relative to the start pose.
        Sample(animator, state, clip.length, step, true, out Vector3[] positions, out Quaternion[] rotations);
        Undo.RecordObject(behaviour, "Bake knock batter root motion");
        Set(behaviour, "rootMotionPositions", positions);
        Set(behaviour, "rootMotionRotations", rotations);
        Set(behaviour, "rootMotionStep", step);
        Set(behaviour, "swingSeconds", clip.length);
        PrefabUtility.RecordPrefabInstancePropertyModifications(behaviour);
        EditorUtility.SetDirty(behaviour);
        Debug.Log("Baked " + positions.Length + " batter root motion samples over " + clip.length + " s.");
    }

    // Plays the state with root motion from its start and records the Animator transform's local
    // pose every step; relative samples start from the identity pose. Restores the Animator after.
    private static void Sample(Animator animator, string state, float length, float step, bool relative,
        out Vector3[] positions, out Quaternion[] rotations)
    {
        Transform t = animator.transform;
        Vector3 savedPosition = t.localPosition;
        Quaternion savedRotation = t.localRotation;
        bool savedRootMotion = animator.applyRootMotion;
        int count = Mathf.CeilToInt(length / step) + 1;
        positions = new Vector3[count];
        rotations = new Quaternion[count];
        try
        {
            if (relative)
            {
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
            }
            animator.applyRootMotion = true;
            animator.Rebind();
            animator.Play(state, 0, 0f);
            animator.Update(0f);
            positions[0] = t.localPosition;
            rotations[0] = t.localRotation;
            for (int i = 1; i < count; i++)
            {
                animator.Update(step);
                positions[i] = t.localPosition;
                rotations[i] = t.localRotation;
            }
        }
        finally
        {
            animator.applyRootMotion = savedRootMotion;
            animator.Rebind();
            t.localPosition = savedPosition;
            t.localRotation = savedRotation;
        }
    }

    private static AnimationClip FindClip(Animator animator, string state)
    {
        UnityEditor.Animations.AnimatorController controller = animator.runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
        if (controller == null || controller.layers.Length == 0) return null;
        foreach (UnityEditor.Animations.ChildAnimatorState child in controller.layers[0].stateMachine.states)
            if (child.state.name == state) return child.state.motion as AnimationClip;
        return null;
    }

    private static void Set<T>(UdonBehaviour behaviour, string name, T value)
    {
        if (!behaviour.publicVariables.TrySetVariableValue(name, value))
            behaviour.publicVariables.TryAddVariable(new UdonVariable<T>(name, value));
    }
}
