using System;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class RngOrbController
    {
        private const BindingFlags AllInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly RngOrbCompatibilitySession _session;
        private readonly MonoBehaviour _owner;
        private readonly PlayMakerFSM _attack;
        private readonly PlayMakerFSM _phase;
        private readonly PlayMakerFSM _control;
        private readonly HealthManager _health;
        private readonly System.Random _random;
        private readonly FieldInfo _orbField;
        private readonly FieldInfo _orbControlField;
        private readonly FieldInfo _finalControlField;
        private float _size;
        private float _speed;

        internal RngOrbController(
            RngOrbCompatibilitySession session, MonoBehaviour owner, PlayMakerFSM attack)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _attack = attack ?? throw new ArgumentNullException(nameof(attack));
            _phase = owner.gameObject.LocateMyFSM("Phase Control") ??
                     throw new InvalidOperationException("Absolute Radiance Phase Control FSM was missing");
            _control = owner.gameObject.LocateMyFSM("Control") ??
                       throw new InvalidOperationException("Absolute Radiance Control FSM was missing");
            _health = owner.GetComponent<HealthManager>() ??
                      throw new InvalidOperationException("Absolute Radiance HealthManager was missing");

            Type ownerType = owner.GetType();
            _random = ownerType.GetField("random", AllInstance)?.GetValue(owner) as System.Random ??
                      new System.Random();
            _orbField = RequireField(ownerType, "_orbspawn");
            _orbControlField = RequireField(ownerType, "_orbcontrol");
            _finalControlField = RequireField(ownerType, "_orbfinalcontrol");
            PickNormalOrb();
        }

        internal void ApplySpawnedOrb()
        {
            try
            {
                int ascentHp = ReadInt(_phase, "P5 Acend");
                if (_health.hp >= ascentHp) PickNormalOrb();

                GameObject orb = _attack.FsmVariables.FindFsmGameObject("Projectile")?.Value;
                if (orb == null) throw new InvalidOperationException("Spawn Fireball did not provide Projectile");
                PlayMakerFSM orbControl = orb.LocateMyFSM("Orb Control") ??
                                            throw new InvalidOperationException("Radiant Orb had no Orb Control FSM");
                bool finalPhase = _health.hp <= ascentHp;
                PlayMakerFSM finalControl = finalPhase ? orb.LocateMyFSM("Final Control") : null;

                _orbField.SetValue(_owner, orb);
                _orbControlField.SetValue(_owner, orbControl);
                if (finalControl != null) _finalControlField.SetValue(_owner, finalControl);
                _session.TrackAndPatch(orb, orbControl, finalControl, finalPhase);

                int damage = CalculateDamage(_size);
                ApplyScaleNow(orb, orbControl, _size);
                ApplyDamageNow(orbControl, damage);
                ApplyMovement(orbControl, ascentHp);
                if (finalPhase)
                {
                    if (finalControl == null)
                        throw new InvalidOperationException("Final-phase Radiant Orb had no Final Control FSM");
                    FloatCompare check = RequireAction<FloatCompare>(finalControl, "Check", 4);
                    check.float1.Value += _size * 2.5f;
                }

                _session.LogConfigured(_size, _speed, damage);
            }
            catch (Exception exception)
            {
                _session.RecordFailure("Configure spawned RNG Radiant Orb", exception);
            }
        }

        internal void PrepareFinalOrb()
        {
            try
            {
                int deathHp = ReadInt(_control, "Death HP");
                int ascentHp = ReadInt(_phase, "P5 Acend");
                if (_health.hp > deathHp + 50 && _health.hp <= ascentHp)
                {
                    _size = UnityEngine.Random.Range(0.5f, 2.5f);
                    _speed = CalculateSpeed(_size, finalPhase: true);
                }
            }
            catch (Exception exception)
            {
                _session.RecordFailure("Prepare final RNG Radiant Orb", exception);
            }
        }

        internal static float CalculateSpeed(float size, bool finalPhase)
        {
            float speed = 80f / Mathf.Pow(Mathf.Pow(size, 0.7f) + 1f, 1.3f) - 6f;
            return finalPhase ? speed * 0.5f : speed;
        }

        internal static int CalculateDamage(float size) => size > 2f ? 3 : size > 1f ? 2 : 1;

        private void PickNormalOrb()
        {
            _size = 2.7f * (float)_random.NextDouble() + 0.3f;
            _speed = CalculateSpeed(_size, finalPhase: false);
        }

        private static void ApplyScaleNow(GameObject orb, PlayMakerFSM orbControl, float size)
        {
            SetScale action = RequireAction<SetScale>(orbControl, "Init", 2);
            action.x = size;
            action.y = size;

            // ObjectPool activates the object before Spawn Fireball stores Projectile, so
            // Init has already consumed the previous pooled values. Apply this roll now.
            Vector3 current = orb.transform.localScale;
            orb.transform.localScale = new Vector3(size, size, current.z);
        }

        private static void ApplyDamageNow(PlayMakerFSM orbControl, int damage)
        {
            SetDamageHeroAmount action = RequireAction<SetDamageHeroAmount>(orbControl, "Init", 5);
            action.damageDealt = damage;
            GameObject target = action.target?.GetSafe(action);
            DamageHero damageHero = target?.GetComponent<DamageHero>();
            if (damageHero == null)
                throw new InvalidOperationException("Radiant Orb Init damage target was missing");
            damageHero.damageDealt = damage;
        }

        private void ApplyMovement(PlayMakerFSM orbControl, int ascentHp)
        {
            ChaseObjectV2 chase = RequireAction<ChaseObjectV2>(orbControl, "Chase Hero", 3);
            chase.speedMax = _speed;
            chase.accelerationForce = (1f + Mathf.Pow(_size, 0.5f)) * _speed;

            ChaseObjectV2 chase2 = RequireAction<ChaseObjectV2>(orbControl, "Chase Hero 2", 4);
            chase2.speedMax = (0.8f - _size / 8f) * _speed;
            chase2.accelerationForce = (0.5f + Mathf.Pow(_size, 0.5f)) * _speed;

            float duration = _size * 1.5f + 1.2f;
            RequireAction<Wait>(orbControl, "Chase Hero", 2).time = duration;
            RequireAction<Wait>(orbControl, "Chase Hero", 4).time = _health.hp >= ascentHp
                ? duration * (0.05f * _size + 0.25f)
                : 0.3f;
            RequireAction<Wait>(orbControl, "Chase Hero 2", 3).time =
                duration * (0.75f - 0.05f * _size);
        }

        private static int ReadInt(PlayMakerFSM fsm, string variable)
        {
            FsmInt value = fsm?.FsmVariables?.FindFsmInt(variable);
            if (value == null) throw new InvalidOperationException($"FSM integer '{variable}' was missing");
            return value.Value;
        }

        private static T RequireAction<T>(PlayMakerFSM fsm, string state, int index)
            where T : FsmStateAction
        {
            T action = fsm?.GetAction<T>(state, index);
            return action ?? throw new InvalidOperationException(
                $"FSM {fsm?.FsmName ?? "missing"}/{state}[{index}] was not {typeof(T).Name}");
        }

        private static FieldInfo RequireField(Type type, string name) =>
            type.GetField(name, AllInstance) ?? throw new MissingFieldException(type.FullName, name);
    }
}
