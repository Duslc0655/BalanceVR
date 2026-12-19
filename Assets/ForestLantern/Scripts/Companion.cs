using System.Collections.Generic;
using UnityEngine;

namespace ForestLantern
{
    /// <summary>
    /// 從石像跑出來的神獸：先在石像頭上冒出來，跳到參道上，之後用四隻腳在地上走，跟在玩家旁邊。
    /// 走路時腿前後擺動（對角步態）、身體輕輕上下；停下來就站好看著玩家。
    /// </summary>
    public class Companion : MonoBehaviour
    {
        [Tooltip("跟在玩家身邊的位置（玩家座標：x 右、z 前），y 不用（貼地走）")]
        public Vector3 followOffset = new Vector3(-0.75f, 0f, 1.5f);
        public float maxSpeed = 2.2f;
        public float acceleration = 4f;
        [Tooltip("離目標多近就停下來")]
        public float stopDistance = 0.25f;
        [Tooltip("地面高度（參道石板的頂面）")]
        public float groundOffset = 0.06f;
        [Tooltip("步伐：每公尺幾步")]
        public float stepsPerMeter = 2.2f;
        public float legSwing = 28f;
        public float bodyBob = 0.02f;
        [Header("會飛的神獸")]
        [Tooltip("飛在離地多高（0 = 在地上走）")]
        public float flyHeight = 0f;
        public float flapSpeed = 7f;
        public float flapAngle = 35f;
        [Tooltip("龍身擺動幅度（公尺）")]
        public float waveAmplitude = 0.035f;

        public bool IsAwake { get; private set; }

        Vector3 scale, home;
        Quaternion homeRot;
        float appear = -1f, hop = -1f, gaitPhase;
        Vector3 hopFrom, hopTo, velocity;
        bool gathered;
        Vector3 gatherPos;
        Transform head, body;
        float floorY; bool floorKnown;
        readonly List<Transform> legsA = new List<Transform>(), legsB = new List<Transform>();
        readonly List<Transform> wings = new List<Transform>(), waves = new List<Transform>(), sways = new List<Transform>();
        readonly List<Quaternion> wingHome = new List<Quaternion>(), swayHome = new List<Quaternion>();
        readonly List<Vector3> waveHome = new List<Vector3>();
        Vector3 bodyHome;
        bool Flying => flyHeight > 0.01f;

        void Remember()
        {
            if (scale != Vector3.zero) return;
            scale = transform.localScale;
            home = transform.position;
            homeRot = transform.rotation;
            // 腿的支點命名 LegPivot_FL / FR / BL / BR；對角兩組交替
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "LegPivot_FL" || t.name == "LegPivot_BR") legsA.Add(t);
                else if (t.name == "LegPivot_FR" || t.name == "LegPivot_BL") legsB.Add(t);
                else if (t.name == "Body" && t.parent == transform) body = t;
                else if (t.name.StartsWith("Wing_")) { wings.Add(t); wingHome.Add(t.localRotation); }
                else if (t.name.StartsWith("Wave_")) { waves.Add(t); waveHome.Add(t.localPosition); }
                else if (t.name.StartsWith("Sway_")) { sways.Add(t); swayHome.Add(t.localRotation); }
            }
            if (body != null) bodyHome = body.localPosition;
        }

        public void ResetCompanion()
        {
            Remember();
            IsAwake = false; gathered = false; appear = hop = -1f; velocity = Vector3.zero;
            transform.SetPositionAndRotation(home, homeRot);
            transform.localScale = scale;
            gameObject.SetActive(false);
        }

        public void AwakenFrom(Vector3 spawn, Vector3 landing)
        {
            Remember();
            IsAwake = true; appear = 0f; hop = -1f; gathered = false; velocity = Vector3.zero;
            hopFrom = spawn; hopTo = landing; hopTo.y = Floor() + groundOffset + flyHeight;
            transform.position = spawn;
            transform.localScale = Vector3.zero;
            gameObject.SetActive(true);
        }

        /// <summary>結算時走到終點燈籠旁邊坐好。</summary>
        static readonly System.Collections.Generic.List<BoxCollider> blockers = new System.Collections.Generic.List<BoxCollider>();

        /// <summary>神獸不會走進這個箱子（例如結算頁前面）。</summary>
        public static void AddBlocker(BoxCollider b) { if (b != null && !blockers.Contains(b)) blockers.Add(b); }

        /// <summary>重來時取消集合，回去跟著玩家。</summary>
        public void Ungather() { gathered = false; }

        /// <summary>點在任何碰撞箱裡（往外留 margin）就推到最近的那一面外面。</summary>
        static Vector3 PushOut(Vector3 p, float margin)
        {
            for (int i = blockers.Count - 1; i >= 0; i--)
            {
                var b = blockers[i];
                if (b == null) { blockers.RemoveAt(i); continue; }
                Transform t = b.transform;
                Vector3 l = t.InverseTransformPoint(p) - b.center;
                Vector3 h = b.size * 0.5f + new Vector3(margin, 0f, margin);
                if (Mathf.Abs(l.x) >= h.x || Mathf.Abs(l.z) >= h.z) continue;
                float dx = h.x - Mathf.Abs(l.x), dz = h.z - Mathf.Abs(l.z);
                if (dx < dz) l.x = Mathf.Sign(l.x == 0f ? 1f : l.x) * h.x;
                else l.z = Mathf.Sign(l.z == 0f ? -1f : l.z) * h.z;
                float y = p.y;
                p = t.TransformPoint(l + b.center);
                p.y = y;
            }
            return p;
        }

        public void GatherAt(Vector3 pos)
        {
            gathered = true; gatherPos = pos; gatherPos.y = Floor() + groundOffset + flyHeight;
        }

        float Floor()
        {
            if (!floorKnown)
            {
                var origin = FindAnyObjectByType<Unity.XR.CoreUtils.XROrigin>();
                floorY = origin != null ? origin.transform.position.y : 0f;
                floorKnown = true;
            }
            return floorY;
        }

        void Update()
        {
            if (!IsAwake) return;
            if (head == null && Camera.main != null) head = Camera.main.transform;
            float dt = Time.deltaTime;

            // 1. 在石像頭上冒出來
            if (appear >= 0f && appear < 1f)
            {
                appear = Mathf.Min(1f, appear + dt / 0.6f);
                float pop = Mathf.Sin(appear * Mathf.PI * 0.5f) * (1f + 0.12f * Mathf.Sin(appear * Mathf.PI));
                transform.localScale = scale * pop;
                FaceTowards(hopTo - transform.position, dt * 3f);
                if (appear >= 1f) hop = 0f;
                return;
            }
            // 2. 跳到參道上（拋物線）
            if (hop >= 0f && hop < 1f)
            {
                hop = Mathf.Min(1f, hop + dt / 0.7f);
                Vector3 p = Vector3.Lerp(hopFrom, hopTo, hop);
                p.y += Mathf.Sin(hop * Mathf.PI) * (Flying ? 0.2f : 0.45f);
                transform.position = p;
                FaceTowards(hopTo - hopFrom, dt * 6f);
                Animate(0f, dt);
                return;
            }

            // 3. 在地上走，跟著玩家
            Vector3 target;
            if (gathered) target = gatherPos;
            else if (head != null)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                target = new Vector3(head.position.x, 0f, head.position.z) + right * followOffset.x + fwd * followOffset.z;
            }
            else return;
            target.y = Floor() + groundOffset + flyHeight;
            if (Flying) target.y += Mathf.Sin(Time.time * 1.6f) * 0.05f;

            Vector3 pos = transform.position;
            pos.y = Flying ? Mathf.Lerp(pos.y, target.y, 1f - Mathf.Exp(-3f * dt)) : target.y;
            target.y = pos.y;
            Vector3 to = target - pos;
            float dist = to.magnitude;
            Vector3 desired = dist > stopDistance ? to.normalized * Mathf.Min(maxSpeed, dist * 1.8f) : Vector3.zero;
            velocity = Vector3.MoveTowards(velocity, desired, acceleration * dt);
            pos += velocity * dt;
            if (blockers.Count > 0) pos = PushOut(pos, 0.3f);
            transform.position = pos;

            float speed = velocity.magnitude;
            if (speed > 0.05f) FaceTowards(velocity, dt * 6f);
            else if (head != null) FaceTowards(head.position - pos, dt * 2f);
            Animate(speed, dt);
        }

        void FaceTowards(Vector3 dir, float k)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), 1f - Mathf.Exp(-k));
        }

        void Animate(float speed, float dt)
        {
            gaitPhase += speed * stepsPerMeter * Mathf.PI * 2f * dt;
            float amount = Mathf.Clamp01(speed / 0.6f);
            float swing = Mathf.Sin(gaitPhase) * legSwing * amount;
            foreach (var l in legsA) l.localRotation = Quaternion.Euler(swing, 0f, 0f);
            foreach (var l in legsB) l.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            if (body != null && !Flying)
                body.localPosition = bodyHome + Vector3.up * Mathf.Abs(Mathf.Sin(gaitPhase)) * bodyBob * amount;

            float t = Time.time;
            // 拍翅：移動時拍快一點，停著時慢慢搧
            float flap = Mathf.Sin(t * flapSpeed * (0.6f + amount * 0.6f)) * flapAngle * (0.5f + amount * 0.5f);
            for (int i = 0; i < wings.Count; i++)
            {
                float side = wings[i].name.EndsWith("L") ? 1f : -1f;
                wings[i].localRotation = wingHome[i] * Quaternion.Euler(0f, 0f, -side * (flap + 15f));
            }
            // 龍身：一節一節像水波往後傳
            for (int i = 0; i < waves.Count; i++)
            {
                float ph = t * 2.2f - i * 0.75f;
                waves[i].localPosition = waveHome[i] + new Vector3(Mathf.Sin(ph) * waveAmplitude * (0.4f + i * 0.12f), Mathf.Cos(ph * 0.8f) * waveAmplitude, 0f);
            }
            // 九尾輕輕搖
            for (int i = 0; i < sways.Count; i++)
                sways[i].localRotation = swayHome[i] * Quaternion.Euler(Mathf.Sin(t * 1.1f + i * 0.7f) * 6f, Mathf.Sin(t * 1.4f + i) * 8f, 0f);
        }
    }
}
