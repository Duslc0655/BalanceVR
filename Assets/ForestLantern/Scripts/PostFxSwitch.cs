using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace ForestLantern
{
    /// <summary>
    /// 後製（泛光、調色、暗角）在電腦上開；Quest 上預設關掉省效能，畫風主要靠卡通著色和光暈，關掉也維持風格。
    /// </summary>
    public class PostFxSwitch : MonoBehaviour
    {
        [Tooltip("Quest（Android）上也開後製。開了較美但較耗電，幀率不穩時關掉")]
        public bool enableOnQuest = false;

        void Start()
        {
            var data = GetComponent<UniversalAdditionalCameraData>();
            if (data == null) return;
            bool android = Application.platform == RuntimePlatform.Android;
            data.renderPostProcessing = !android || enableOnQuest;
        }
    }
}
