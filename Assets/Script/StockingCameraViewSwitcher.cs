using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class StockingCameraViewSwitcher : MonoBehaviour
{
    public CinemachineCamera firstCamera;
    public CinemachineCamera secondCamera;
    public Button firstButton;
    public Button secondButton;
    public StockingMousePull[] pulls;
    public Color selectedColor=new Color(.28f,.43f,.53f,.96f);
    public Color idleColor=new Color(.07f,.09f,.12f,.86f);
    public int CurrentView {get;private set;}=-1;
    PrioritySettings firstPriority,secondPriority;
    bool prioritiesCaptured;

    void OnEnable()
    {
        if(!Application.isPlaying || !firstCamera || !secondCamera)return;
        firstPriority=firstCamera.Priority;secondPriority=secondCamera.Priority;prioritiesCaptured=true;
        SelectFirstView();
    }
    public void SelectFirstView()=>SelectView(0);
    public void SelectSecondView()=>SelectView(1);
    public void SelectView(int index)
    {
        if(index<0||index>1||!firstCamera||!secondCamera)return;
        // End the current grab before the camera starts moving.
        if(CurrentView!=index && pulls!=null)foreach(var pull in pulls)if(pull)pull.ReleasePull();
        int priority=Mathf.Max(firstPriority.Value,secondPriority.Value)+10;
        firstCamera.Priority=index==0?priority:priority-1;
        secondCamera.Priority=index==1?priority:priority-1;
        CurrentView=index;
        if(firstButton && firstButton.targetGraphic)firstButton.targetGraphic.color=index==0?selectedColor:idleColor;
        if(secondButton && secondButton.targetGraphic)secondButton.targetGraphic.color=index==1?selectedColor:idleColor;
    }
    void OnDisable()
    {
        if(prioritiesCaptured)
        {if(firstCamera)firstCamera.Priority=firstPriority;if(secondCamera)secondCamera.Priority=secondPriority;prioritiesCaptured=false;}
        CurrentView=-1;
    }
}
