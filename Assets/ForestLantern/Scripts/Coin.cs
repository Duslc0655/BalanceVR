using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestLantern
{
    /// <summary>
    /// 大廳桌上的硬幣：按住握把鍵拿起、放開會掉（有物理），丟進招財貓前的投錢箱就開始遊戲。
    /// 掉在地上一下子就回到桌上。電腦測試（沒戴頭顯）按 G 會自動把一枚硬幣投進去。
    /// </summary>
    public class Coin : MonoBehaviour
    {
        public SidePosture posture;
        [Tooltip("手離硬幣多近可以拿（公尺）")]
        public float grabRadius = 0.13f;
        [Tooltip("掉在地上幾秒後回到桌上")]
        public float returnDelay = 1.5f;

        public static readonly List<Coin> all = new List<Coin>();
        static InputAction gripLeft, gripRight, pcInsert;
        static int inputFrame = -1;

        public bool Held => heldBy >= 0;
        /// <summary>玩家拿起過硬幣（之後就不再顯示握把鍵提示）。</summary>
        public static bool EverGrabbed { get; private set; }
        int heldBy = -1;
        bool falling, offered;
        float landedTimer = -1f;
        Vector3 restPos, lastPos, lastVel;
        Quaternion restRot;
        Rigidbody body;
        Collider col;
        // 電腦測試：自動飛進錢箱
        float flyT = -1f;
        Vector3 flyFrom;

        void Awake()
        {
            restPos = transform.position;
            restRot = transform.rotation;
            body = gameObject.AddComponent<Rigidbody>();
            body.mass = 0.02f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            if (gripLeft == null)
            {
                gripLeft = new InputAction("CoinGripLeft", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
                gripRight = new InputAction("CoinGripRight", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
                pcInsert = new InputAction("CoinPc", InputActionType.Button, "<Keyboard>/g");
            }
            gripLeft.Enable(); gripRight.Enable(); pcInsert.Enable();
        }

        void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        void OnDisable()
        {
            all.Remove(this);
            if (heldBy >= 0) CandleHand.ExternalGrip[heldBy] = false;
        }

        static void ProcessInput(SidePosture posture)
        {
            if (inputFrame == Time.frameCount || posture == null) return;
            inputFrame = Time.frameCount;
            var lobby = LobbyGame.Instance;
            if (lobby != null && lobby.Started) return;

            if (!SidePosture.HeadsetActive)
            {
                if (pcInsert.WasPressedThisFrame() && lobby != null && lobby.box != null)
                    foreach (var c in all)
                        if (!c.Held && !c.falling && c.flyT < 0f) { c.FlyIntoBox(); break; }
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                bool down = (i == 0 ? gripLeft : gripRight).IsPressed();
                Coin held = null;
                foreach (var c in all) if (c.heldBy == i) held = c;
                if (held != null && !down) { held.Release(); continue; }
                if (held != null || !down || !posture.HandsLive) continue;
                Vector3 hp = posture.HandPos((SidePosture.Side)i);
                Coin best = null; float bestD = float.MaxValue;
                foreach (var c in all)
                {
                    if (c.Held || c.flyT >= 0f) continue;
                    float d = Vector3.Distance(hp, c.transform.position);
                    if (d < c.grabRadius && d < bestD) { best = c; bestD = d; }
                }
                if (best != null) best.Grab(i);
            }
        }

        void Grab(int hand)
        {
            Freeze();
            heldBy = hand;
            EverGrabbed = true;
            falling = false;
            landedTimer = -1f;
            CandleHand.ExternalGrip[hand] = true;
            Haptics.Pulse(hand == 0 ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.2f, 0.05f);
        }

        void Release()
        {
            if (heldBy < 0) return;
            CandleHand.ExternalGrip[heldBy] = false;
            heldBy = -1;
            falling = true;
            if (col != null) col.enabled = true;
            body.isKinematic = false;
            body.linearVelocity = Vector3.ClampMagnitude(lastVel, 3f);
            body.angularVelocity = Random.onUnitSphere * 4f;
        }

        void Freeze()
        {
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            body.isKinematic = true;
            if (col != null) col.enabled = false;
        }

        void FlyIntoBox()
        {
            Freeze();
            flyT = 0f;
            flyFrom = transform.position;
        }

        void Update()
        {
            ProcessInput(posture);
            if (offered) return;

            if (flyT >= 0f)
            {
                var box = LobbyGame.Instance != null ? LobbyGame.Instance.box : null;
                if (box == null) { flyT = -1f; return; }
                flyT = Mathf.Min(1f, flyT + Time.deltaTime / 0.9f);
                Vector3 to = box.bounds.center;
                Vector3 p = Vector3.Lerp(flyFrom, to, flyT);
                p.y += Mathf.Sin(flyT * Mathf.PI) * 0.5f;
                transform.position = p;
                transform.Rotate(0f, 0f, 720f * Time.deltaTime, Space.Self);
                if (flyT >= 1f) Offer();
                return;
            }

            if (heldBy >= 0 && posture != null)
            {
                var s = (SidePosture.Side)heldBy;
                Quaternion r = posture.HandRot(s);
                // 捏在食指和大拇指之間：手把前方一點、往下一點，硬幣立著
                transform.SetPositionAndRotation(posture.HandPos(s) + r * new Vector3(0f, -0.02f, 0.035f), r * Quaternion.Euler(90f, 0f, 0f));
            }

            Vector3 pos = transform.position;
            // 拿在手上直接放進投入口，或丟進去都算
            var lb = LobbyGame.Instance != null ? LobbyGame.Instance.box : null;
            if ((heldBy >= 0 || falling) && lb != null && lb.bounds.Contains(pos)) { Offer(); return; }
            if (Time.deltaTime > 0f) lastVel = Vector3.Lerp(lastVel, (pos - lastPos) / Time.deltaTime, 0.5f);
            lastPos = pos;

            // 掉到地上（或桌子以外的地方停住）→ 回到桌上
            if (falling)
            {
                if (pos.y < restPos.y - 0.25f || body.linearVelocity.sqrMagnitude < 0.0004f)
                    landedTimer = landedTimer < 0f ? 0f : landedTimer + Time.deltaTime;
                if (landedTimer > returnDelay || pos.y < -2f) ReturnToTable();
            }
        }

        void ReturnToTable()
        {
            Freeze();
            falling = false;
            landedTimer = -1f;
            transform.SetPositionAndRotation(restPos, restRot);
            lastPos = restPos; lastVel = Vector3.zero;
        }

        void OnTriggerEnter(Collider other)
        {
            if (offered || other.GetComponent<OfferingBox>() == null) return;
            if (!falling && heldBy < 0) return;
            Offer();
        }

        /// <summary>硬幣進了錢箱：消失，通知大廳開始遊戲。</summary>
        void Offer()
        {
            if (offered) return;
            offered = true;
            if (heldBy >= 0) { CandleHand.ExternalGrip[heldBy] = false; heldBy = -1; }
            Freeze();
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            if (LobbyGame.Instance != null) LobbyGame.Instance.OnCoinOffered();
        }
    }
}
