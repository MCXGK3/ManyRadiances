using IL.HutongGames.PlayMaker;
// Adapted from Hoo-Knows/HollowKnight.ChallengeMode, ForgottenLightU.cs.
// Copyright (c) 2022 Hoo-Knows, MIT License. See THIRD-PARTY-NOTICES.md.
using  Random= System.Random;
using PMFsmFloat = HutongGames.PlayMaker.FsmFloat;

namespace ManyRadiances
{
    public class forgottenlight:MonoBehaviour
    {
        private PlayMakerFSM absradAttackFSM;
        private PlayMakerFSM absradChoiceFSM;
        private Random random=new();

        private float beamsRotation;

        private List<GameObject> swordsCW=new List<GameObject>();
        private List<GameObject> swordsCCW=new List<GameObject>();
        private AudioClip swordsClip;

        private GameObject swordWall;

        private GameObject orbBeam;
        private AudioClip orbBeamAnticClip;
        private AudioClip orbBeamFireClip;

        private AudioSource audioSource;

        // These actions live on pooled projectile objects. Replacing their FsmFloat
        // fields without restoring them leaks Forgotten Light behaviour into later fights.
        private static readonly Dictionary<SetVelocityAsAngle, PMFsmFloat> SwordSpeedSnapshots =
            new Dictionary<SetVelocityAsAngle, PMFsmFloat>();
        private static readonly Dictionary<FloatAdd, PMFsmFloat> SwordCurveSnapshots =
            new Dictionary<FloatAdd, PMFsmFloat>();
        private static readonly Dictionary<iTweenMoveBy, SwordWallSnapshot> SwordWallSnapshots =
            new Dictionary<iTweenMoveBy, SwordWallSnapshot>();

        internal static int PendingPooledMutationCount =>
            SwordSpeedSnapshots.Count + SwordCurveSnapshots.Count + SwordWallSnapshots.Count;
        internal static int LastPooledRestoreCount { get; private set; }

        internal static void BeginPooledTrackingSession()
        {
            RestorePooledProjectileState();
            LastPooledRestoreCount = 0;
        }

        private void Awake()
        {
            absradAttackFSM = gameObject.LocateMyFSM("Attack Commands");
            absradChoiceFSM = gameObject.LocateMyFSM("Attack Choices");
            audioSource = gameObject.GetComponent<AudioSource>();
        }


        private void Start()
        {
            ModifyEyeBeams();
            ModifySwordBurst();
            ModifySwordWall();
            ModifyOrbs();
            ModifyClimb();
        }

        private void ModifyEyeBeams()
        {
            //Pick random rotation direction
            absradAttackFSM.InsertCustomAction("NF Glow", () =>
            {
                if (absradChoiceFSM.FsmVariables.FindFsmInt("Arena").Value == 1) beamsRotation = 0.2f;
                else beamsRotation = 0.14f;
                beamsRotation *= random.Next(0, 2) == 0 ? -1f : 1f;
            }, 0);

            //Add rotation to eye beams
            string[] state = new string[] { "EB 1", "EB 2", "EB 3", "EB 7", "EB 8", "EB 9" };
            int[] index = new int[] { 6, 6, 6, 5, 5, 5 };
            int[] beamNum = new int[] { 1, 2, 3, 1, 2, 3 };
            for (int i = 0; i < 6; i++)
            {
                string stateLocal = state[i];
                int indexLocal = index[i];
                int beamNumLocal = beamNum[i];

                GameObject beams;
                if (i == 0 || i == 3)
                {
                    beams = absradAttackFSM.GetAction<GetRotation>(stateLocal, indexLocal).gameObject.GameObject.Value;
                }
                else
                {
                    beams = absradAttackFSM.GetAction<SetRotation>(stateLocal, indexLocal).gameObject.GameObject.Value;
                }
                absradAttackFSM.InsertCustomAction(stateLocal, () =>
                {
                    StartCoroutine(EyeBeams(beams, beamNumLocal));
                }, indexLocal);
            }

            //Make eye beams last longer
            int[] audioIndex = new int[] { 2, 3, 3, 2, 2, 2 };
            int[] offset = new int[] { 0, 0, 0, 1, 1, 1 };
            for (int i = 0; i < 6; i++)
            {
                absradAttackFSM.GetAction<AudioPlayerOneShotSingle>(state[i], audioIndex[i]).delay = 0.5f;
                absradAttackFSM.GetAction<SendEventByName>(state[i], 9 - offset[i]).delay = 0.5f;
                absradAttackFSM.GetAction<SendEventByName>(state[i], 10 - offset[i]).delay = 2f;
                absradAttackFSM.GetAction<Wait>(state[i], 11 - offset[i]).time = 1.75f;
            }

            //Prevent last eye beam from disappearing early
            absradAttackFSM.GetAction<Wait>("EB 3", 11).time = 2f;
            absradAttackFSM.GetAction<Wait>("EB 9", 10).time = 2f;

            //Change light beam rotation to be consistently dodgeable
            state = new string[] { "EB 2", "EB 3", "EB 8", "EB 9" };
            for (int i = 0; i < 4; i++)
            {
                absradAttackFSM.GetAction<RandomFloat>(state[i], 0).min = 45f;
                absradAttackFSM.GetAction<RandomFloat>(state[i], 0).max = 45f;
            }
        }

        private IEnumerator EyeBeams(GameObject beams, int num)
        {
            for (int i = 0; i < 190; i++)
            {
                if (beams == null) break;
                beams.transform.Rotate(0f, 0f, beamsRotation * (num % 2 == 0 ? 1f : -1f), Space.Self);
                yield return new WaitForSeconds(0.01f);
            }
            if (beams != null)
            {
                foreach (PlayMakerFSM fsm in beams.GetComponentsInChildren<PlayMakerFSM>())
                {
                    fsm.SetState("End");
                }
            }
            yield break;
        }

        private void ModifySwordBurst()
        {
            //Reset swords list
            absradAttackFSM.InsertCustomAction("Dir", () =>
            {
                swordsCW.Clear();
                swordsCCW.Clear();
            }, 0);

            //Always spawn clockwise because we only edit the clockwise FSM states
            absradAttackFSM.GetAction<SendRandomEvent>("Dir", 2).weights[1] = 0f;

            //Track swords
            absradAttackFSM.InsertCustomAction("CW Spawn", () =>
            {
                if (!absradAttackFSM.FsmVariables.FindFsmBool("Repeated").Value)
                {
                    swordsCW.Add(absradAttackFSM.FsmVariables.FindFsmGameObject("Attack Obj").Value);
                }
                else
                {
                    swordsCCW.Add(absradAttackFSM.FsmVariables.FindFsmGameObject("Attack Obj").Value);
                }
            }, 1);

            //Manually make swords fire
            swordsClip = absradAttackFSM.GetAction<AudioPlayerOneShotSingle>("CW Fire", 1).audioClip.Value as AudioClip;
            absradAttackFSM.RemoveAction("CW Fire", 1);
            absradAttackFSM.RemoveAction("CW Fire", 0);
            absradAttackFSM.InsertCustomAction("CW Fire", () =>
            {
                StartCoroutine(SwordBurst());
            }, 0);

            //Spawn second wave before firing
            absradAttackFSM.InsertCustomAction("CW Fire", () =>
            {
                if (!absradAttackFSM.FsmVariables.FindFsmBool("Repeated").Value)
                {
                    absradAttackFSM.SetState("CW Restart");
                    absradAttackFSM.FsmVariables.FindFsmBool("Repeated").Value = true;
                }
            }, 0);
        }

        private IEnumerator SwordBurst()
        {
            //FSM located in sharedassets407.assets
            yield return new WaitForSeconds(0.2f);
            if (audioSource != null) audioSource.PlayOneShot(swordsClip);
            yield return new WaitForSeconds(0.3f);

            //Change sword speed and curve
            foreach (GameObject sword in swordsCW)
            {
                MutateSword(sword, "Fire CW", 30f);
                /*sword.LocateMyFSM("Control").RemoveAction("Recycle", 0);
                sword.LocateMyFSM("Control").InsertCustomAction("Recycle", () => {
                    if (sword != null)  Destroy(sword);
                }, 0);*/
                sword.LocateMyFSM("Control").SendEvent("FAN ATTACK CW");
                
            }
            foreach (GameObject sword in swordsCCW)
            {
                MutateSword(sword, "Fire CCW", -30f);
                /*sword.LocateMyFSM("Control").RemoveAction("Recycle", 0);
                sword.LocateMyFSM("Control").InsertCustomAction("Recycle", () => {
                    if(sword!=null) Destroy(sword);
                }, 0);*/
                sword.LocateMyFSM("Control").SendEvent("FAN ATTACK CCW");
            }
            yield break;
        }

        private void ModifySwordWall()
        {
            //Find swords and change ease type
            string[] state = new string[] { "Comb Top", "Comb L", "Comb R", "Comb Top 2", "Comb L 2", "Comb R 2" };
            for (int i = 0; i < 6; i++)
            {
                string stateLocal = state[i];
                absradAttackFSM.InsertCustomAction(stateLocal, () =>
                {
                    swordWall = absradAttackFSM.FsmVariables.FindFsmGameObject("Attack Obj").Value;
                    //FSM located in sharedassets407.assets
                    iTweenMoveBy movement = swordWall.LocateMyFSM("Control").GetAction<iTweenMoveBy>("Tween", 0);
                    if (!SwordWallSnapshots.ContainsKey(movement))
                        SwordWallSnapshots[movement] = new SwordWallSnapshot(movement.speed, movement.easeType);
                    movement.easeType = iTween.EaseType.easeInOutQuad;
                    movement.speed = 14f;
                    /*swordWall.LocateMyFSM("Control").RemoveAction("Recycle", 0);
                    swordWall.LocateMyFSM("Control").InsertCustomAction("Recycle", () =>
                    {
                        if (swordWall != null) Destroy(swordWall);
                    }, 0);*/
                }, 3);
            }
        }

        private void ModifyOrbs()
        {
            //Find orbs and edit FSM
            absradAttackFSM.InsertCustomAction("Spawn Fireball", () =>
            {
                GameObject orb = absradAttackFSM.FsmVariables.FindFsmGameObject("Projectile").Value;
                //Modding.Logger.Log("Orb Found");
                orbBeam = absradAttackFSM.FsmVariables.FindFsmGameObject("Ascend Beam").Value;
                //Modding.Logger.Log("Beam Found");
                //FSM located in sharedassets407.assets
                string[] fsm = new string[] { "Orb Control", "Orb Control", "Final Control" };
                string[] state = new string[] { "Impact", "Stop Particles", "Recycle" };
                int[] actionNum = new int[] { 12, 3, 1 };
                for (int i = 0; i < 3; i++)
                {

                    string fsmLocal = fsm[i];
                    string stateLocal = state[i];
                    int actionNumLocal = actionNum[i];
                    //orb.LocateMyFSM(fsmLocal).GetActions<Action>().Length = 0;
                    PlayMakerFSM orbFsm = orb.LocateMyFSM(fsmLocal);
                    if (orbFsm.GetValidState(stateLocal).Actions.Length > actionNumLocal)
                    {
                        orbFsm.RemoveAction(stateLocal, 0);
                    }
                    orbFsm.InsertCustomAction(stateLocal, () =>
                    {       
                            //Log(a);
                            StartCoroutine(Orbs(orb.transform.position));
                            //Modding.Logger.Log("STARTCOROUTINE  ERROR"+a);

                    }, 0);
                    //Modding.Logger.Log("Coroutine "+i+" OK");
                }
                orb.LocateMyFSM("Orb Control").RemoveAction("Recycle", 0);
                orb.LocateMyFSM("Orb Control").InsertCustomAction("Recycle", () =>
                {
                    if (orb != null) Destroy(orb);
                }, 0);
                orb.LocateMyFSM("Final Control").RemoveAction("Recycle", 1);
                orb.LocateMyFSM("Final Control").InsertCustomAction("Recycle", () =>
                {
                    if (orb != null) Destroy(orb);
                }, 1);
            }, 2);

            //Get audio clips
            orbBeamAnticClip = absradAttackFSM.GetAction<AudioPlayerOneShotSingle>("Aim", 1).audioClip.Value as AudioClip;
            orbBeamFireClip = absradAttackFSM.GetAction<AudioPlayerOneShotSingle>("Aim", 3).audioClip.Value as AudioClip;
        }

        //Trigger2dEventLayer 
        //RecycleSelf rec();
        private IEnumerator Orbs(Vector3 pos)
        {
            //Create beam
            //Log("BEGIN"+ i);
            GameObject beam = Instantiate(orbBeam, pos, Quaternion.identity);
            //Log("Instantiate OK"+i);
            beam.transform.Rotate(0f, 0f, -90f, Space.Self);
            //Log("Rotate OK"+i);
            beam.transform.position += new Vector3(0f, 20f, 0f);
            //Log(pos);
            PlayMakerFSM beamFSM = beam.LocateMyFSM("Control");
            //Log("FSM  OK" + i);
            beam.SetActive(true);
            //Log("Set Active OK" + i);

            //Fire beam
            beamFSM.SendEvent("ANTIC");
            AudioSource.PlayClipAtPoint(orbBeamAnticClip, pos, 1f);
            //Log("ANTIC   OK" + i);
            yield return new WaitForSeconds(0.5f);
            beamFSM.SendEvent("FIRE");
            AudioSource.PlayClipAtPoint(orbBeamFireClip, pos, 1f);
            //Log("FIRE  OK" + i);
            yield return new WaitForSeconds(0.5f);
            beamFSM.SendEvent("END");
            //Log("END   OK" + i);
            yield return new WaitForSeconds(1f);
            Destroy(beam);
            //Log("Destroy  OK" + i);
            yield break;
        }

        private void ModifyClimb()
        {
            //Make accuracy perfect
            absradAttackFSM.GetAction<RandomFloat>("Aim", 4).min = 0f;
            absradAttackFSM.GetAction<RandomFloat>("Aim", 4).max = 0f;

            //Decrease fire delay
            absradAttackFSM.GetAction<SendEventByName>("Aim", 9).delay = 0.3f;
            absradAttackFSM.GetAction<AudioPlayerOneShotSingle>("Aim", 3).delay = 0.3f;
        }
        private void Log(object mes)
        {
            Modding.Logger.Log("[forgottenlight]: "+mes);
        }

        private void OnDestroy()
        {
            int restored = RestorePooledProjectileState();
            Log($"成功销毁；已恢复 {restored} 个对象池 FSM 参数");
        }

        internal static int RestorePooledProjectileState()
        {
            int restored = 0;
            foreach (KeyValuePair<SetVelocityAsAngle, PMFsmFloat> snapshot in SwordSpeedSnapshots)
            {
                if (snapshot.Key == null) continue;
                snapshot.Key.speed = snapshot.Value;
                restored++;
            }
            foreach (KeyValuePair<FloatAdd, PMFsmFloat> snapshot in SwordCurveSnapshots)
            {
                if (snapshot.Key == null) continue;
                snapshot.Key.add = snapshot.Value;
                restored++;
            }
            foreach (KeyValuePair<iTweenMoveBy, SwordWallSnapshot> snapshot in SwordWallSnapshots)
            {
                if (snapshot.Key == null) continue;
                snapshot.Key.speed = snapshot.Value.Speed;
                snapshot.Key.easeType = snapshot.Value.EaseType;
                restored++;
            }
            SwordSpeedSnapshots.Clear();
            SwordCurveSnapshots.Clear();
            SwordWallSnapshots.Clear();
            if (restored > 0) LastPooledRestoreCount = restored;
            return restored;
        }

        private static void MutateSword(GameObject sword, string stateName, float curve)
        {
            PlayMakerFSM control = sword?.LocateMyFSM("Control");
            SetVelocityAsAngle velocity = control?.GetAction<SetVelocityAsAngle>(stateName, 0);
            FloatAdd rotation = control?.GetAction<FloatAdd>(stateName, 2);
            if (velocity == null || rotation == null) return;
            if (!SwordSpeedSnapshots.ContainsKey(velocity))
                SwordSpeedSnapshots[velocity] = velocity.speed;
            if (!SwordCurveSnapshots.ContainsKey(rotation))
                SwordCurveSnapshots[rotation] = rotation.add;
            velocity.speed = 12f;
            rotation.add = curve;
        }

        private sealed class SwordWallSnapshot
        {
            public SwordWallSnapshot(PMFsmFloat speed, iTween.EaseType easeType)
            {
                Speed = speed;
                EaseType = easeType;
            }
            public PMFsmFloat Speed { get; }
            public iTween.EaseType EaseType { get; }
        }


    }
}
