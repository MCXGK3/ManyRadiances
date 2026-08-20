using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class RigidbodyMutationTracker
    {
        private readonly ModuleLog _log;
        private readonly Dictionary<int, BodyState> _states = new Dictionary<int, BodyState>();

        public RigidbodyMutationTracker(ModuleLog log) { _log = log; }

        public void SetGravityScale(Rigidbody2D body, float value)
        {
            if (body == null) throw new NullReferenceException("Rigidbody2D target is null");
            BodyState state = StateFor(body);
            if (!state.GravityCaptured)
            {
                state.GravityBaseline = body.gravityScale;
                state.GravityCaptured = true;
            }
            else if (!Mathf.Approximately(body.gravityScale, state.GravityLastWritten))
            {
                state.GravityBaseline = body.gravityScale;
            }
            body.gravityScale = value;
            state.GravityLastWritten = body.gravityScale;
        }

        public void SetVelocity(Rigidbody2D body, Vector2 value)
        {
            if (body == null) throw new NullReferenceException("Rigidbody2D target is null");
            BodyState state = StateFor(body);
            if (!state.VelocityCaptured)
            {
                state.VelocityBaseline = body.velocity;
                state.VelocityCaptured = true;
            }
            else if (body.velocity != state.VelocityLastWritten)
            {
                state.VelocityBaseline = body.velocity;
            }
            body.velocity = value;
            state.VelocityLastWritten = body.velocity;
        }

        public bool Restore()
        {
            int gravityRestored = 0;
            int velocityRestored = 0;
            int externallyPreserved = 0;
            int destroyed = 0;
            bool complete = true;
            foreach (BodyState state in _states.Values)
            {
                try
                {
                    Rigidbody2D body = state.Body;
                    if (body == null)
                    {
                        destroyed++;
                        continue;
                    }
                    bool preserved = false;
                    if (state.GravityCaptured)
                    {
                        if (Mathf.Approximately(body.gravityScale, state.GravityLastWritten))
                        {
                            body.gravityScale = state.GravityBaseline;
                            gravityRestored++;
                        }
                        else preserved = true;
                    }
                    if (state.VelocityCaptured)
                    {
                        if (body.velocity == state.VelocityLastWritten)
                        {
                            body.velocity = state.VelocityBaseline;
                            velocityRestored++;
                        }
                        else preserved = true;
                    }
                    if (preserved) externallyPreserved++;
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, "Restore tracked Rigidbody2D mutation");
                }
            }
            if (_states.Count > 0)
                _log.Info($"Restored tracked Rigidbody2D state: bodies={_states.Count}, " +
                          $"gravity={gravityRestored}, velocity={velocityRestored}, " +
                          $"externalPreserved={externallyPreserved}, destroyed={destroyed}");
            _states.Clear();
            return complete;
        }

        private BodyState StateFor(Rigidbody2D body)
        {
            int id = body.GetInstanceID();
            if (_states.TryGetValue(id, out BodyState state)) return state;
            state = new BodyState(body);
            _states.Add(id, state);
            return state;
        }

        private sealed class BodyState
        {
            public BodyState(Rigidbody2D body) { Body = body; }
            public Rigidbody2D Body { get; }
            public bool GravityCaptured { get; set; }
            public float GravityBaseline { get; set; }
            public float GravityLastWritten { get; set; }
            public bool VelocityCaptured { get; set; }
            public Vector2 VelocityBaseline { get; set; }
            public Vector2 VelocityLastWritten { get; set; }
        }
    }

    public static class RigidbodyMutationTrackerProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetGravityScale(Rigidbody2D body, float value)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySetRigidbodyGravity(caller, body, value)) body.gravityScale = value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetVelocity(Rigidbody2D body, Vector2 value)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySetRigidbodyVelocity(caller, body, value)) body.velocity = value;
        }
    }
}
