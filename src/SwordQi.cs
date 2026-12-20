using System.Collections.Generic;
using UnityEngine;

namespace SwordImmortal
{
    /// <summary>
    /// 普通剑气（E）的伤害/生命周期；视觉由 SwordVfx.SpawnQi 负责。所有客户端生成本地副本以便同步命中特效，
    /// 只有房主/单人调用 EnemyHealth.Hurt。
    /// 敌人的碰撞体挂在 EnemyParent 下面，EnemyHealth 在 Enemy 子物体上，所以必须走 EnemyParent → Enemy.Health，
    /// 不能直接 GetComponentInParent<EnemyHealth>()（上一版打不到人的根因）。
    /// </summary>
    internal sealed class SwordQiProjectile : MonoBehaviour
    {
        private Vector3 _dir;
        private float _traveled;
        private float _speed;
        private float _range;
        private float _radius;
        private int _damage;
        private bool _impactDone;
        private readonly HashSet<EnemyHealth> _hit = new HashSet<EnemyHealth>();
        private readonly Collider[] _buffer = new Collider[64];

        internal static void Launch(Vector3 origin, Vector3 dir, int damage, float speed, float range, float radius)
        {
            GameObject go = new GameObject("SwordImmortal_QiStrike");
            go.transform.position = origin;
            if (dir != Vector3.zero) go.transform.rotation = Quaternion.LookRotation(dir);
            SwordQiProjectile p = go.AddComponent<SwordQiProjectile>();
            p._dir = dir.normalized;
            p._damage = damage;
            p._speed = speed;
            p._range = range;
            p._radius = radius;
        }

        internal static Enemy ResolveEnemy(Collider c)
        {
            if (c == null) return null;
            EnemyParent ep = c.GetComponentInParent<EnemyParent>();
            if (ep == null) return c.GetComponentInParent<Enemy>();
            EnemyRigidbody er = ep.GetComponentInChildren<EnemyRigidbody>();
            if (er != null && er.enemy != null) return er.enemy;
            Enemy direct = ep.GetComponentInChildren<Enemy>();
            if (direct != null) return direct;
            return c.GetComponentInParent<Enemy>();
        }

        private void Update()
        {
            float step = _speed * Time.deltaTime;
            if (step <= 0f) return;
            Vector3 prev = transform.position;
            Vector3 next = prev + _dir * step;
            transform.position = next;
            _traveled += step;
            Sweep(prev, next);
            if (_traveled >= _range) Destroy(gameObject);
        }

        private void Sweep(Vector3 prev, Vector3 next)
        {
            bool canHurt = SemiFunc.IsMasterClientOrSingleplayer();
            float dist = Vector3.Distance(prev, next);
            float seg = Mathf.Max(0.6f, _radius * 0.55f);
            int samples = Mathf.Clamp(Mathf.CeilToInt(dist / seg), 1, 32);
            for (int s = 1; s <= samples; s++)
            {
                Vector3 p = Vector3.Lerp(prev, next, (float)s / samples);
                int count = Physics.OverlapSphereNonAlloc(p, _radius, _buffer, ~0, QueryTriggerInteraction.Collide);
                for (int k = 0; k < count; k++)
                {
                    Collider c = _buffer[k];
                    if (c == null) continue;
                    Enemy enemy = ResolveEnemy(c);
                    if (enemy == null) continue;
                    EnemyHealth eh = enemy.Health;
                    if (eh == null || eh.dead || _hit.Contains(eh)) continue;
                    _hit.Add(eh);
                    if (!_impactDone)
                    {
                        _impactDone = true;
                        Vector3 hp = c.ClosestPoint(p);
                        SwordVfx.SpawnImpact(hp, -_dir, 0.6f);
                        SwordAudio.PlayQiHit();
                    }
                    if (canHurt && !eh.dead && !eh.deadImpulse) eh.Hurt(_damage, _dir);
                }
            }
        }
    }
}
