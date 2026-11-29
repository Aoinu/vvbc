using TMPro;
using Tsukimi;
using UnityEngine;

// One control of the umpire console (UmpireConsole.prefab): the Button's OnClick (or the input
// field's OnEndEdit) sends "_Press" (or "_Submit") here, and this forwards its action and index to
// the console. Display and decisions are the console's; this holds nothing else.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class UmpireConsoleButtonBehaviour : TsukimiBehaviour
{
    public UmpireConsoleBehaviour console;
    [Tooltip("UmpireConsoleBehaviour.Act* constant.")]
    public int action;
    [Tooltip("Which cell, row, team or lamp the action is for.")]
    public int index;
    [Tooltip("The input field whose text _Submit sends (team names).")]
    public TMP_InputField input;

    public void _Press()
    {
        if (console != null) console.Press(action, index);
    }

    public void _Submit()
    {
        if (console != null && input != null) console.SubmitText(action, index, input.text);
    }
}
