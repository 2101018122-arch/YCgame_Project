using System.Collections.Generic;
using UnityEngine;

namespace Duel
{
    /// <summary>
    /// 手中的 3D 实体牌：当前牌在画面右下方，下一张牌更靠后更小。
    ///
    /// 出牌飞行动画（按制作人要求重做）：
    ///   1. 从手中向正前方飞出
    ///   2. 左右方向由按键决定：A → 向左偏移，D → 向右偏移
    ///   3. 中轴自旋：绕牌面法线高速旋转，方向跟着按键
    ///   4. 滚翻：绕牌的横轴翻滚半圈（180°），方向同样跟着按键
    /// 飞完即回收，不再落地保留。
    /// </summary>
    public sealed class CardHandView : MonoBehaviour
    {
        public DuelGame game;
        public Transform viewCamera;
        public Font font;

        // 制作人手动输入的三个卡槽点位：X/Z 相同，只有高度依次下移 0.033
        // 当前牌 y=-0.333 / 第二张 y=-0.366 / 第三张 y=-0.399
        static readonly Vector3 CurrentPosition = new Vector3(0f, -0.333f, 0.777f);
        static readonly Vector3 NextPosition = new Vector3(0f, -0.366f, 0.777f);
        static readonly Vector3 ThirdPosition = new Vector3(0f, -0.399f, 0.777f);

        static readonly Vector3 CurrentEuler = new Vector3(60f, 0f, 0f);
        static readonly Vector3 NextEuler = new Vector3(60f, 0f, 0f);
        static readonly Vector3 ThirdEuler = new Vector3(60f, 0f, 0f);

        public const float CurrentScale = 0.74f;
        const float NextScale = 0.74f;
        const float ThirdScale = 0.74f;

        [Header("出牌飞行参数")]
        [Tooltip("飞行时长（秒）—— 越短弧线越低越平")]
        public float flyDuration = 0.55f;
        [Tooltip("重力加速度（越大落得越快）")]
        public float gravity = 14f;
        [Tooltip("落点离敌人中线多远（左右两侧）")]
        public float sideOffset = 1.05f;
        [Tooltip("落点相对敌人的前后偏移（正数=飞得更远）")]
        public float landForward = 0.30f;
        [Tooltip("向前的力随机浮动（米，落点前后）")]
        public float forwardJitter = 0.60f;
        [Tooltip("两侧的力随机浮动（米，落点左右）")]
        public float sideJitter = 0.45f;
        [Tooltip("飞行时长的随机浮动（秒）")]
        public float durationJitter = 0.08f;
        [Tooltip("中轴自旋的圈数（基准）")]
        public float spinTurns = 3f;
        [Tooltip("自旋圈数的随机浮动（圈）")]
        public float spinJitter = 0.25f;

        [Tooltip("地面上最多保留多少张（一局结束会清空）")]
        public int maxLandedCards = 50;
        [Tooltip("下一张牌升上来的动画时长（秒）")]
        public float promoteDuration = 0.22f;

        [Header("物理材质")]
        [Tooltip("弹性（0 = 不弹，1 = 完全弹）")]
        public float cardBounciness = 0.20f;
        [Tooltip("每次落地后中轴自旋速度保留的比例（越小球停得越快）")]
        public float spinDampingOnBounce = 0.30f;
        [Tooltip("第一次落地后把牌面摆平所需的时间（秒）")]
        public float flattenDuration = 0.12f;
        [Tooltip("摩擦系数（越小越滑）")]
        public float cardFriction = 0.35f;
        [Tooltip("速度低于这个值就认为落定并冻结")]
        public float settleSpeed = 0.35f;
        [Tooltip("角速度低于这个值就认为落定并冻结")]
        public float settleSpin = 3f;
        [Tooltip("贴地后至少再动这么久才冻结（秒），让弹跳/滑动看得见")]
        public float minGroundedTime = 0.45f;
        [Tooltip("最长飞行时间（保险，超时强制落地）")]
        public float maxFlightTime = 3.0f;

        sealed class Flight
        {
            public CardView View;
            public float T;
            public float Duration;
            public float GroundedT;     // 已经贴地多久
            public Vector3 SpinAxis;    // 中轴自旋轴（世界坐标）
            public float SpinDegPerSec; // 自旋角速度（度/秒），由代码精确驱动
            public bool WasGrounded;    // 上一帧是否贴地（用来识别"落地"这一瞬间）
            public bool Flattened;      // 是否已经做过"落地摆平"
            public Quaternion FlatFrom;
            public Quaternion FlatTo;
            public float FlatT;
        }

        readonly List<Flight> flights = new List<Flight>();
        readonly List<CardView> pool = new List<CardView>();
        readonly List<CardView> landed = new List<CardView>();

        const float FloorY = 0.05f;

        CardView current;
        CardView next;
        CardView third;
        Material faceMaterial;
        PhysicMaterial cardPhysicsMaterial;
        Transform landedRoot;
        float idleTime;

        /// <summary>牌在卡槽之间往上顶的过渡（出牌后：第二张→第一张，第三张→第二张）。</summary>
        sealed class SlotShift
        {
            public CardView View;
            public Vector3 FromPos;
            public Vector3 ToPos;
            public Quaternion FromRot;
            public Quaternion ToRot;
            public float FromScale;
            public float ToScale;
            public float T;
        }

        readonly List<SlotShift> shifts = new List<SlotShift>();

        void Awake()
        {
            if (font == null) font = DuelFont.Get();

            // ★ 2026-12-08：改用 CardView 的兼容工厂。原来写死 Shader.Find("Standard")，
            //   Standard 在 URP 下是粉红；_Glossiness 也是 Standard 专有属性名。
            faceMaterial = CardView.CreateOpaqueMaterial();
            CardView.SetBaseColor(faceMaterial, new Color(0.055f, 0.065f, 0.10f));
            CardView.SetSmoothness(faceMaterial, 0.25f);

            GameObject root = new GameObject("LandedCards");
            root.transform.SetParent(transform, false);
            landedRoot = root.transform;

            // 物理材质：有弹性、很滑（和地面取 Minimum 摩擦 / Maximum 弹性）
            cardPhysicsMaterial = new PhysicMaterial("CardPhysics");
            cardPhysicsMaterial.bounciness = Mathf.Clamp01(cardBounciness);
            cardPhysicsMaterial.bounceCombine = PhysicMaterialCombine.Maximum;
            cardPhysicsMaterial.dynamicFriction = Mathf.Max(0f, cardFriction);
            cardPhysicsMaterial.staticFriction = Mathf.Max(0f, cardFriction * 1.3f);
            cardPhysicsMaterial.frictionCombine = PhysicMaterialCombine.Minimum;

            // 重力用 Inspector 上的值（默认 14，比现实快，手感更利落）
            Physics.gravity = new Vector3(0f, -Mathf.Abs(gravity), 0f);
        }

        public void Refresh(CardDef currentCard, CardDef nextCard, CardDef thirdCard)
        {
            // 当前牌
            if (currentCard != null)
            {
                if (current == null) current = Take();
                current.gameObject.SetActive(true);
                current.SetCard(currentCard);
                // 正在往上顶的牌不要被 Refresh 拉回终点位置，否则动画会跳
                if (!IsShifting(current)) Place(current.transform, CurrentPosition, CurrentEuler, CurrentScale);
            }
            else if (current != null)
            {
                GiveBack(current);
                current = null;
            }

            // 第二张
            if (nextCard != null)
            {
                if (next == null) next = Take();
                next.gameObject.SetActive(true);
                next.SetCard(nextCard);
                if (!IsShifting(next)) Place(next.transform, NextPosition, NextEuler, NextScale);
            }
            else if (next != null)
            {
                GiveBack(next);
                next = null;
            }

            // 第三张
            if (thirdCard != null)
            {
                if (third == null) third = Take();
                third.gameObject.SetActive(true);
                third.SetCard(thirdCard);
                if (!IsShifting(third)) Place(third.transform, ThirdPosition, ThirdEuler, ThirdScale);
            }
            else if (third != null)
            {
                GiveBack(third);
                third = null;
            }

            ApplyTextVisibility();
        }

        bool IsShifting(CardView view)
        {
            if (view == null) return false;
            for (int i = 0; i < shifts.Count; i++) if (shifts[i].View == view) return true;
            return false;
        }

        /// <summary>出牌：向前的冲量 + 重力，一边绕中轴自旋一边落到敌人左右两侧的地面。</summary>
        public void PlayCard(char direction)
        {
            if (current == null) return;

            CardView flyingCard = current;
            flyingCard.transform.SetParent(null, true);
            shifts.RemoveAll(s => s.View == flyingCard);

            // 按键决定落点是敌人的左侧还是右侧，同时决定自旋方向
            float side = direction == 'L' ? -1f : 1f;
            Vector3 start = flyingCard.transform.position;

            // 落点：敌人左右两侧的地面
            Vector3 enemyPos = EnemyBase();

            // 每一次出手的「力」都有一点随机：
            //   向前 —— 落点前后浮动；两侧 —— 落点左右浮动
            float forwardForce = landForward + Random.Range(-forwardJitter, forwardJitter);
            float lateralForce = side * (sideOffset + Random.Range(-sideJitter, sideJitter));

            Vector3 end = new Vector3(
                enemyPos.x + lateralForce,
                FloorY,
                enemyPos.z + forwardForce);

            // 出牌的牌一定是完整尺寸（它可能刚从"下一张"升上来，还没走完动画）
            flyingCard.transform.localScale = Vector3.one * CurrentScale;

            // 力度不同 → 飞行时间也略有差别
            float duration = Mathf.Max(0.1f, flyDuration + Random.Range(-durationJitter, durationJitter));

            // 真实物理：把目标落点反解成出手速度，之后完全交给 Rigidbody（重力/弹跳/摩擦）
            float g = Mathf.Max(0.1f, gravity);
            Vector3 delta = end - start;
            Vector3 velocity = new Vector3(
                delta.x / duration,
                (delta.y + 0.5f * g * duration * duration) / duration,
                delta.z / duration);

            // 自旋：纯中轴（牌面法线），不做任何 Y 轴偏转。
            // 注意：交给刚体角速度会被求解器/阻尼吃掉（实测 62 → 25 rad/s），
            // 所以旋转由代码精确驱动，刚体只负责位置。
            float spinTotal = -side * (spinTurns + Random.Range(-spinJitter, spinJitter)) * 360f;
            Vector3 spinAxis = flyingCard.transform.forward;

            flyingCard.BeginPhysics(cardPhysicsMaterial);
            flyingCard.Launch(velocity, Vector3.zero);

            flights.Add(new Flight
            {
                View = flyingCard,
                T = 0f,
                Duration = duration,
                SpinAxis = spinAxis.normalized,
                SpinDegPerSec = spinTotal / duration
            });

            current = next;
            next = third;
            third = null;

            // 往上顶：第二张→第一张，第三张→第二张（同时进行）
            if (current != null) StartShift(current, CurrentPosition, CurrentEuler, CurrentScale);
            if (next != null) StartShift(next, NextPosition, NextEuler, NextScale);
            ApplyTextVisibility();
        }

        /// <summary>只有最上面那张牌显示文字，下面的只留牌边。</summary>
        void ApplyTextVisibility()
        {
            if (current != null) current.SetTextVisible(true);
            if (next != null) next.SetTextVisible(false);
            if (third != null) third.SetTextVisible(false);
        }

        /// <summary>开始把一张牌往上顶一个卡槽。</summary>
        void StartShift(CardView view, Vector3 toPos, Vector3 toEuler, float toScale)
        {
            shifts.Add(new SlotShift
            {
                View = view,
                FromPos = view.transform.localPosition,
                ToPos = toPos,
                FromRot = view.transform.localRotation,
                ToRot = Quaternion.Euler(toEuler),
                FromScale = view.transform.localScale.x,
                ToScale = toScale,
                T = 0f
            });
        }

        void UpdateShifts()
        {
            if (shifts.Count == 0) return;

            for (int i = shifts.Count - 1; i >= 0; i--)
            {
                SlotShift s = shifts[i];
                // 手牌用不受时间缩放影响的计时：顿帧（hit stop）时手牌不该卡住
                s.T += Time.unscaledDeltaTime;

                float k = Mathf.Clamp01(s.T / Mathf.Max(0.01f, promoteDuration));
                float e = Mathf.SmoothStep(0f, 1f, k);

                Transform t = s.View.transform;
                t.localPosition = Vector3.Lerp(s.FromPos, s.ToPos, e);
                t.localRotation = Quaternion.Slerp(s.FromRot, s.ToRot, e);
                t.localScale = Vector3.one * Mathf.Lerp(s.FromScale, s.ToScale, e);

                if (k >= 1f)
                {
                    t.localPosition = s.ToPos;
                    t.localRotation = s.ToRot;
                    t.localScale = Vector3.one * s.ToScale;
                    shifts.RemoveAt(i);
                    if (shifts.Count == 0) ApplyTextVisibility();
                }
            }
        }

        void Update()
        {
            // 手牌呼吸/上顶都用 unscaled：顿帧（hit stop）期间手牌不该僵住
            idleTime += Time.unscaledDeltaTime;

            UpdateShifts();

            // 第三人称 / 敌人视角时把手牌藏起来（手牌挂在相机上，会挡在镜头前）
            bool handVisible = !DevCheats.HideHandCards;
            SetCardObjectsActive(current, handVisible);
            SetCardObjectsActive(next, handVisible);
            SetCardObjectsActive(third, handVisible);

            // 三张牌每帧都锁死在自己的卡槽上。
            // 之前只重设最上面那张，第 2/3 张被上顶动画带偏后就再也回不来（表现为「没跟过来」）。
            if (current != null && !IsShifting(current))
            {
                Transform t = current.transform;
                Vector3 pos = CurrentPosition;
                pos.y += Mathf.Sin(idleTime * 1.6f) * 0.004f;   // 只给最上面这张一点浮动
                if (t.parent != viewCamera) t.SetParent(viewCamera, false);
                t.localPosition = pos;
                t.localRotation = Quaternion.Euler(CurrentEuler.x + Mathf.Sin(idleTime * 1.1f) * 1.2f,
                    CurrentEuler.y, CurrentEuler.z);
                t.localScale = Vector3.one * CurrentScale;
            }

            if (next != null && !IsShifting(next))
                Place(next.transform, NextPosition, NextEuler, NextScale);

            if (third != null && !IsShifting(third))
                Place(third.transform, ThirdPosition, ThirdEuler, ThirdScale);

            UpdateFlying();
        }

        void SetCardObjectsActive(CardView view, bool active)
        {
            if (view == null) return;
            if (view.gameObject.activeSelf != active) view.gameObject.SetActive(active);
        }

        /// <summary>自旋放在 LateUpdate：物理每帧会写回 transform，只有渲染前这一步才不会被覆盖。</summary>
        void LateUpdate()
        {
            for (int i = 0; i < flights.Count; i++)
            {
                Flight f = flights[i];
                if (f.View == null) continue;

                // 第一次落地后的"摆平"过渡
                // ★ 必须判断 f.Flattened：飞行途中 FlatT 也是 0，
                //   否则会对一个未初始化的四元数做 Slerp，牌就会乱转（之前"反向旋转"的根源）
                if (f.Flattened && f.FlatT < flattenDuration)
                {
                    f.FlatT += Time.deltaTime;
                    float k = Mathf.Clamp01(f.FlatT / Mathf.Max(0.01f, flattenDuration));
                    f.View.transform.rotation = Quaternion.Slerp(f.FlatFrom, f.FlatTo, Mathf.SmoothStep(0f, 1f, k));
                    continue;
                }

                if (f.SpinDegPerSec == 0f) continue;
                f.View.transform.Rotate(f.SpinAxis, f.SpinDegPerSec * Time.deltaTime, Space.World);
            }
        }

        /// <summary>把牌摆成与地面平行。
        /// 关键：不强制"牌面朝上"——哪一面更接近朝上就保留哪一面，
        /// 否则任何背面朝下落地的情况都会强行翻 180°（看起来就是"一定会翻面"）。
        /// 朝向沿用牌自己的"上边"方向，只做纯俯仰，不产生 Y 轴转动。</summary>
        static Quaternion FlatRotation(Transform card)
        {
            // 1. 决定保留哪一面：法线本来就朝上 → 牌面朝上；本来朝下 → 背面朝上
            Vector3 targetNormal = Vector3.Dot(card.forward, Vector3.up) >= 0f ? Vector3.up : Vector3.down;

            // 2. 牌的"上边"投到水平面，作为朝向
            Vector3 heading = Vector3.ProjectOnPlane(card.up, Vector3.up);
            heading.y = 0f;
            if (heading.sqrMagnitude < 0.0001f)
            {
                heading = Vector3.ProjectOnPlane(card.right, Vector3.up);
                heading.y = 0f;
            }
            if (heading.sqrMagnitude < 0.0001f) heading = Vector3.forward;
            heading.Normalize();

            return Quaternion.LookRotation(targetNormal, heading);
        }

        void UpdateFlying()
        {
            for (int i = flights.Count - 1; i >= 0; i--)
            {
                Flight f = flights[i];
                f.T += Time.deltaTime;

                if (f.View == null || f.View.body == null)
                {
                    flights.RemoveAt(i);
                    continue;
                }

                // 必须已经贴地 + 速度慢下来 + 在地上待够一会儿，才算落定
                bool grounded = f.View.transform.position.y < FloorY + 0.15f;

                // 每次落地瞬间：中轴自旋大幅降速
                if (grounded && !f.WasGrounded)
                {
                    f.SpinDegPerSec *= Mathf.Clamp01(spinDampingOnBounce);

                    // 第一次落地：立刻把牌面摆成与地面平行（牌面朝上）
                    if (!f.Flattened)
                    {
                        f.Flattened = true;
                        f.SpinDegPerSec = 0f;
                        f.FlatFrom = f.View.transform.rotation;
                        f.FlatTo = FlatRotation(f.View.transform);
                        f.FlatT = 0f;
                    }
                }
                f.WasGrounded = grounded;
                f.GroundedT = grounded ? f.GroundedT + Time.deltaTime : 0f;

                bool slow = f.View.body.velocity.magnitude < settleSpeed
                         && f.View.body.angularVelocity.magnitude < settleSpin;
                bool settled = (f.T > f.Duration * 0.55f && f.GroundedT > minGroundedTime && slow)
                            || f.T > maxFlightTime;

                if (settled)
                {
                    Land(f);
                    flights.RemoveAt(i);
                }
            }
        }

        /// <summary>敌人脚下的地面位置（落点以它为中心）。</summary>
        Vector3 EnemyBase()
        {
            if (game != null && game.enemyRig != null)
            {
                Vector3 p = game.enemyRig.transform.position;
                return new Vector3(p.x, FloorY, p.z);
            }

            if (viewCamera != null)
            {
                Vector3 p = viewCamera.position + viewCamera.forward * 3.0f;
                return new Vector3(p.x, FloorY, p.z);
            }

            return new Vector3(0f, FloorY, 3f);
        }


        /// <summary>落定：原地冻结（保留它自然停下的姿态），一局内最多留 50 张。</summary>
        void Land(Flight f)
        {
            CardView view = f.View;
            if (view == null) return;

            // 如果"落地摆平"还没走完就被冻结，直接补到位，避免停在半倾斜状态
            if (f.Flattened && f.FlatT < flattenDuration)
            {
                view.transform.rotation = f.FlatTo;
                f.FlatT = flattenDuration;
            }

            view.FreezePhysics();

            // 别陷进地面
            Vector3 p = view.transform.position;
            if (p.y < FloorY) p.y = FloorY;
            view.transform.position = p;
            view.transform.localScale = Vector3.one * CurrentScale;
            view.transform.SetParent(landedRoot, true);

            landed.Add(view);
            while (landed.Count > Mathf.Max(1, maxLandedCards))
            {
                GiveBack(landed[0]);
                landed.RemoveAt(0);
            }
        }

        /// <summary>重开一局时清空还没飞完的牌和地上的牌。</summary>
        public void ClearLanded()
        {
            for (int i = 0; i < landed.Count; i++) GiveBack(landed[i]);
            landed.Clear();

            for (int i = 0; i < flights.Count; i++) GiveBack(flights[i].View);
            flights.Clear();

            shifts.Clear();
        }

        void Place(Transform t, Vector3 localPosition, Vector3 euler, float scale)
        {
            if (t.parent != viewCamera) t.SetParent(viewCamera, false);
            t.localPosition = localPosition;
            t.localRotation = Quaternion.Euler(euler);
            t.localScale = Vector3.one * scale;
        }

        CardView Take()
        {
            if (pool.Count > 0)
            {
                CardView reused = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
                return reused;
            }

            CardView created = CardView.Create(viewCamera, font, "Card_3D", faceMaterial);
            return created;
        }

        void GiveBack(CardView view)
        {
            if (view == null) return;
            shifts.RemoveAll(s => s.View == view);
            view.EndPhysics();
            view.gameObject.SetActive(false);
            view.transform.SetParent(transform, false);
            pool.Add(view);
        }
    }
}
