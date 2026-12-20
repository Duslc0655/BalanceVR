using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestLantern
{
    /// <summary>
    /// 大廳桌上的硬幣：按住握把鍵拿起、放開會掉（有物理），丟進招財貓前的投錢箱就開始遊戲。
    /// 一定要玩家自己放手讓硬幣掉進去才算（拿在手上碰到投錢箱不算）。掉了就留在地上，可以再撿起來。
    /// 電腦測試（沒戴頭顯）：滑鼠左鍵（或 G）把最近的硬幣拿到眼前，走到投錢箱上面再按一次放手。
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
        /// <summary>電腦測試時「拿在眼前」用的手編號。</summary>
        const int PcHand = 2;

        void Awake()
        {
            restPos = transform.position;
            restRot = transform.rotation;
            body = gameObject.AddComponent<Rigidbody>();
            body.mass = 0.02f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;   // 硬幣很薄，用連續碰撞才不會穿過地面
            body.isKinematic = true;
            col = GetComponent<Collider>();
            if (col != null) col.enabled = false;
            if (gripLeft == null)
            {
                gripLeft = new InputAction("CoinGripLeft", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
                gripRight = new InputAction("CoinGripRight", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
                pcInsert = new InputAction("CoinPc", InputActionType.Button, "<Keyboard>/g");
                pcInsert.AddBinding("<Mouse>/leftButton");   // 電腦測試：滑鼠左鍵拿起／放手
            }
            gripLeft.Enable(); gripRight.Enable(); pcInsert.Enable();
            IgnorePlayerOnCoinFloor();
        }

        static bool floorIgnored;

        /// <summary>廣場的硬幣地板只給硬幣用：玩家（CharacterController）不跟它碰撞，走路不會被頂起來。</summary>
        static void IgnorePlayerOnCoinFloor()
        {
            if (floorIgnored) return;
            floorIgnored = true;
            var floors = new List<Collider>();
            foreach (var c in FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
                if (c.name == "PlazaFloor") floors.Add(c);
            foreach (var cc in FindObjectsByType<CharacterController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var f in floors) Physics.IgnoreCollision(cc, f, true);
        }

        void OnDestroy() { floorIgnored = false; }

        void OnEnable() { if (!all.Contains(this)) all.Add(this); }
        void OnDisable()
        {
            all.Remove(this);
            if (heldBy >= 0 && heldBy < 2) CandleHand.ExternalGrip[heldBy] = false;
        }

        static void ProcessInput(SidePosture posture)
        {
            if (inputFrame == Time.frameCount || posture == null) return;
            inputFrame = Time.frameCount;
            var lobby = LobbyGame.Instance;
            if (lobby != null && lobby.Started) return;

            if (!SidePosture.HeadsetActive)
            {
                if (!pcInsert.WasPressedThisFrame()) return;
                Coin pcHeld = null;
                foreach (var c in all) if (c.heldBy == PcHand) pcHeld = c;
                if (pcHeld != null) { pcHeld.Release(); return; }
                var cam = Camera.main;
                if (cam == null) return;
                Coin near = null; float nearD = 3f;   // 3 公尺內最近的一枚
                foreach (var c in all)
                {
                    if (c.Held || c.offered) continue;
                    float d = Vector3.Distance(cam.transform.position, c.transform.position);
                    if (d < nearD) { near = c; nearD = d; }
                }
                if (near != null) near.Grab(PcHand);
                return;
            }
            for (int i = 0; i < 2; i++)
            {
                // 手把：按住握把鍵；手部追蹤：食指拇指捏合（快捏起來＝選擇，捏起來＝拿起）
                var pinch = SidePosture.UsingHand((SidePosture.Side)i) ? HandTracking.State(i) : HandTracking.Pinch.Open;
                bool down = (i == 0 ? gripLeft : gripRight).IsPressed() || pinch == HandTracking.Pinch.Closed;
                Coin held = null;
                foreach (var c in all) if (c.heldBy == i) held = c;
                if (held != null && !down) { held.Release(); continue; }
                if (held != null || !posture.HandsLive) continue;
                if (!down && pinch != HandTracking.Pinch.Near) continue;
                // 手部追蹤：用捏合點找硬幣（硬幣很小，捏在指尖）
                Vector3 hp = posture.HandPos((SidePosture.Side)i);
                if (pinch != HandTracking.Pinch.Open && HandTracking.TryGetPinchPoint(i, out Vector3 pp) && posture.Space != null) hp = posture.Space.TransformPoint(pp);
                Coin best = null; float bestD = float.MaxValue;
                foreach (var c in all)
                {
                    if (c.Held || c.offered) continue;
                    float d = Vector3.Distance(hp, c.transform.position);
                    if (d < c.grabRadius && d < bestD) { best = c; bestD = d; }
                }
                if (best == null) continue;
                if (down) { SelectPulse.Clear(best); best.Grab(i); }
                else SelectPulse.Hover(best);
            }
        }

        void Grab(int hand)
        {
            Freeze();
            heldBy = hand;
            EverGrabbed = true;
            falling = false;
            landedTimer = -1f;
            if (hand == PcHand) return;
            CandleHand.ExternalGrip[hand] = true;
            Haptics.Pulse(hand == 0 ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.2f, 0.05f);
        }

        void Release()
        {
            if (heldBy < 0) return;
            if (heldBy < 2) CandleHand.ExternalGrip[heldBy] = false;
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

        void Update()
        {
            ProcessInput(posture);
            if (offered) return;

            if (heldBy == PcHand)
            {
                // 電腦測試：硬幣拿在眼前下方，看哪裡就跟到哪裡
                var cam = Camera.main;
                if (cam != null)
                {
                    Transform h = cam.transform;
                    transform.SetPositionAndRotation(h.position + h.forward * 0.45f - Vector3.up * 0.12f, Quaternion.LookRotation(h.forward) * Quaternion.Euler(90f, 0f, 0f));
                }
            }
            else if (heldBy >= 0 && posture != null)
            {
                var s = (SidePosture.Side)heldBy;
                Quaternion r = posture.HandRot(s);
                // 捏在食指和大拇指之間：手把前方一點、往下一點，硬幣立著
                Vector3 at = posture.HandPos(s) + r * new Vector3(0f, -0.02f, 0.035f);
                // 手部追蹤：直接放在兩根手指捏住的地方
                if (SidePosture.UsingHand(s) && HandTracking.TryGetPinchPoint(heldBy, out Vector3 pp) && posture.Space != null) at = posture.Space.TransformPoint(pp);
                transform.SetPositionAndRotation(at, r * Quaternion.Euler(90f, 0f, 0f));
            }

            Vector3 pos = transform.position;
            // 一定要放手讓硬幣掉進去才算（拿在手上碰到不算）
            var lb = LobbyGame.Instance != null ? LobbyGame.Instance.box : null;
            if (falling && lb != null && lb.bounds.Contains(pos)) { Offer(); return; }
            if (Time.deltaTime > 0f) lastVel = Vector3.Lerp(lastVel, (pos - lastPos) / Time.deltaTime, 0.5f);
            lastPos = pos;

            // 掉下去就留在原地（地上或桌上），玩家可以再撿起來；只有掉出世界才回到桌上
            if (falling)
            {
                if (body.linearVelocity.sqrMagnitude < 0.0004f)
                    landedTimer = landedTimer < 0f ? 0f : landedTimer + Time.deltaTime;
                else landedTimer = -1f;
                if (landedTimer > 0.5f) { falling = false; landedTimer = -1f; }   // 停住了，不再算「正在掉」
                if (pos.y < -2f) ReturnToTable();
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
            if (!falling) return;
            Offer();
        }

        /// <summary>硬幣進了投錢箱：消失，通知大廳開始遊戲。</summary>
        void Offer()
        {
            if (offered) return;
            offered = true;
            if (heldBy >= 0 && heldBy < 2) CandleHand.ExternalGrip[heldBy] = false;
            heldBy = -1;
            Freeze();
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            if (LobbyGame.Instance != null) LobbyGame.Instance.OnCoinOffered();
        }
    }
}
