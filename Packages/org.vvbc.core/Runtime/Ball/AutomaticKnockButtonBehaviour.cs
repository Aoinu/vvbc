using Tsukimi;
using UnityEngine;

// One control of the automatic knock panel: the Button's OnClick sends "_Press" here, and this
// forwards its action and index to the panel. It holds nothing else.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AutomaticKnockButtonBehaviour : TsukimiBehaviour
{
    public AutomaticKnockPanelBehaviour panel;
    [Tooltip("AutomaticKnockPanelBehaviour.Act* constant.")]
    public int action;
    [Tooltip("Which position, type, setting step or mode the action is for.")]
    public int index;

    public void _Press()
    {
        if (panel != null) panel.Press(action, index);
    }
}
