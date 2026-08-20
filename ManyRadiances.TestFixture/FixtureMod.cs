using Modding;
using System.Collections.Generic;
using System.Collections;
using UnityEngine;

namespace ManyRadiances.TestFixture
{
    public sealed class FixtureMod : Mod, ITogglableMod
    {
        public FixtureMod() : base("ManyRadiances Test Fixture") { }
        public override string GetVersion() => "1.2.3.4";
        public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects) { }
        public void Unload() { }

        public static void PersistForInstrumentationTest(GameObject gameObject)
        {
            Object.DontDestroyOnLoad(gameObject);
        }

        public static AssetBundle LoadBundleForInstrumentationTest(byte[] bytes) => AssetBundle.LoadFromMemory(bytes);

        public static void MutatePlayerDataForInstrumentationTest(
            PlayerData playerData, Vector3 position, bool facingRight, bool invincible)
        {
            playerData.isInvincible = invincible;
            playerData.SetHazardRespawn(position, facingRight);
        }

        public static void MutateExternalObjectsForInstrumentationTest(GameObject target, PlayMakerFSM fsm)
        {
            Object.Destroy(target);
            fsm.SendEvent("FSM CANCEL");
        }

        public static void MutateRigidbodyForInstrumentationTest(Rigidbody2D body, Vector2 velocity)
        {
            body.gravityScale = 0f;
            body.velocity = velocity;
        }
    }

    public sealed class FixtureBehaviour : MonoBehaviour
    {
        public Coroutine StartTracked(IEnumerator routine) => StartCoroutine(routine);
    }
}
