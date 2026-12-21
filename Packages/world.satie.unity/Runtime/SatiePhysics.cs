// SatiePhysics.cs: Unity's physics behind the sound. Unity's solver says what touched what and
// how fast; the contact law (in the native core, the web runtime's own numbers) decides what is
// heard. Nothing here decides a level or picks a bank: this file measures and reports.
//
//   SatieBody     on each object that can touch or be touched (added by name from the contact table,
//                 or by hand): forwards Unity's collision messages.
//   SatiePhysics  one per game, started by itself when the compiled scene has a contact table:
//                 registers the bodies, steps the contact layer after each physics step, takes
//                 footsteps and wheels from the game, and (optionally) measures occlusion with
//                 Unity's own raycast.
//
// A physics step allocates nothing here (Unity's "Reuse Collision Callbacks", on by default, covers
// the Collision object itself).
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Satie.Core
{
    /// Marks an object as a body of the contact table, or names the material of one that is not
    /// (the ground, a wall). Put it on the object that has the Rigidbody, or on the collider's
    /// object when there is no Rigidbody: that is the object Unity sends collision messages to.
    public class SatieBody : MonoBehaviour
    {
        [Tooltip("The body's id in the scene (a host id). Empty = this object's name. An id the scene does not know only names a material.")]
        public string bodyId = "";
        [Tooltip("What it is made of, for a thing the scene does not list (the ground, a wall): a hit against it picks the soft or the hard set. Empty = the table's material for a listed body, else unknown.")]
        public string material = "";

        internal uint handle = SatieNative.None, materialHandle = SatieNative.None;
        internal int occluder = -1;
        internal int generation = -1;
        internal Rigidbody body;
        internal bool hasBody;

        public string Id { get { return string.IsNullOrEmpty(bodyId) ? name : bodyId; } }

        void OnCollisionEnter(Collision collision) { SatiePhysics p = SatiePhysics.Instance; if (p != null) p.Entered(this, collision); }
        void OnCollisionStay(Collision collision) { SatiePhysics p = SatiePhysics.Instance; if (p != null) p.Stayed(this, collision); }
        // OnCollisionExit is not needed: a slide or a roll is released when the reports stop (the law's hold time).
    }

    public class SatiePhysics : MonoBehaviour
    {
        public static SatiePhysics Instance { get; private set; }

        [Tooltip("scene.contacts.json. Empty = Resources/SatieCore/scene.contacts")]
        public TextAsset contactsJson;
        [Tooltip("Measure what stands between the ears and each placed sound with Physics.Linecast, and muffle it.")]
        public bool occlusion = true;
        [Tooltip("The layers that block sound.")]
        public LayerMask occluders = ~0;

        /// The contact layer, once a scene with a library of ABI 7 is loaded; null before, and with an older library.
        public SatieContacts Contacts { get; private set; }
        /// An impact at or over the gate speed: the body's id, the other's (null when it is not a body) and the closing speed in m/s.
        public event Action<string, string, float> Hit;

        SatieCoreBehaviour host;
        SatieContactTable table;
        int generation;
        bool told;
        string[] bodyIds = new string[0];
        float nextBind;
        int bindTries;
        readonly Dictionary<string, uint> surfaces = new Dictionary<string, uint>();
        // Occlusion, one entry per source of the manifest.
        float[] heard = new float[0], target = new float[0], loss = new float[0], targetLoss = new float[0], nextAt = new float[0], sentAmount = new float[0], sentLoss = new float[0];
        Vector3[] lastAt = new Vector3[0];
        bool[] tested = new bool[0];
        Transform[] owner = new Transform[0];
        float lastProbe = -1f;
        int created;

        // A game assigns nothing: when the compiled scene came with a contact table, one starts by itself.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Instance != null) return;
            if (Resources.Load<TextAsset>("SatieCore/scene.contacts") == null) return;
            GameObject go = new GameObject("SatiePhysics");
            go.AddComponent<SatiePhysics>();
            DontDestroyOnLoad(go);
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        void OnEnable() { StartCoroutine(AfterPhysics()); }

        void OnDestroy()
        {
            if (host != null) host.Loaded -= Load;
            if (Contacts != null) { Contacts.Dispose(); Contacts = null; }
            if (Instance == this) Instance = null;
        }

        // Unity delivers collision messages after the physics step and before WaitForFixedUpdate resumes,
        // so the layer decides in the same step the solver resolved, with no step of delay.
        IEnumerator AfterPhysics()
        {
            WaitForFixedUpdate wait = new WaitForFixedUpdate();
            while (true)
            {
                yield return wait;
                if (Contacts != null) Contacts.Update(Time.fixedTime);
            }
        }

        // (Re)build the layer for the scene the behaviour has loaded. Bodies are registered again by id.
        void Load()
        {
            if (Contacts != null) { Contacts.Dispose(); Contacts = null; }
            generation++;
            surfaces.Clear();
            SatieSession session = host != null ? host.Session : null;
            if (session == null) return;
            TextAsset json = contactsJson != null ? contactsJson : Resources.Load<TextAsset>("SatieCore/scene.contacts");
            table = json != null ? JsonUtility.FromJson<SatieContactTable>(json.text) : null;
            int sources = session.Manifest.sources.Length;
            heard = new float[sources]; target = new float[sources]; loss = new float[sources]; targetLoss = new float[sources];
            nextAt = new float[sources]; sentAmount = new float[sources]; sentLoss = new float[sources];
            lastAt = new Vector3[sources]; tested = new bool[sources]; owner = new Transform[sources];
            lastProbe = -1f;
            // A signal's value before the game publishes it: a loop that follows a slide nobody has sent rests silent.
            if (table != null)
                foreach (SatieContactSignalEntry s in table.signalList)
                    if (s.hasInitial) host.Signal(s.name, s.initial);
            if (!SatieContacts.Available)
            {
                if (!told) Debug.LogWarning("Satie: the native library on this platform is older than ABI 7. Physical contacts make no sound, events play at full level and geometry does not occlude, until the package's library for this platform is rebuilt.");
                told = true;
                return;
            }
            try { Contacts = new SatieContacts(session, table); }
            catch (Exception e) { Debug.LogError(e.Message); return; }
            Contacts.Warning = Warn;
            Contacts.Hit = Notify;
            int count = 0;
            if (table != null) foreach (SatieContactBody b in table.bodyList) count = Math.Max(count, (int)Contacts.Body(b.id) + 1);
            bodyIds = new string[count];
            if (table != null) foreach (SatieContactBody b in table.bodyList) { uint h = Contacts.Body(b.id); if (h != SatieNative.None) bodyIds[h] = b.id; }
            bindTries = 0;
            nextBind = 0f;
        }

        static void Warn(string line) { Debug.LogWarning("Satie contacts, " + line); }

        void Notify(uint body, uint other, float speed)
        {
            if (Hit == null || body >= bodyIds.Length) return;
            Hit(bodyIds[body], other < bodyIds.Length ? bodyIds[other] : null, speed);
        }

        // Put a SatieBody on each listed body's object, found by name as hosts are.
        void BindBodies()
        {
            if (table == null) return;
            foreach (SatieContactBody b in table.bodyList)
            {
                Transform t = host.BoundTo(b.id);
                GameObject go = t != null ? t.gameObject : GameObject.Find(string.IsNullOrEmpty(b.@object) ? b.id : b.@object);
                if (go == null) continue;
                // The object Unity sends collision messages to: the Rigidbody's, else the collider's.
                Rigidbody rb = go.GetComponentInParent<Rigidbody>();
                GameObject target = rb != null ? rb.gameObject : go;
                SatieBody marker = target.GetComponent<SatieBody>();
                if (marker == null) { marker = target.AddComponent<SatieBody>(); marker.bodyId = b.id; }
            }
        }

        void Resolve(SatieBody b)
        {
            if (b.generation == generation) return;
            b.generation = generation;
            b.handle = Contacts.Body(b.Id);
            b.materialHandle = string.IsNullOrEmpty(b.material) ? SatieNative.None : Contacts.Material(b.material);
            b.body = b.GetComponent<Rigidbody>();
            b.hasBody = b.body != null;
        }

        static float Mass(SatieBody b) { return b.hasBody && !b.body.isKinematic ? b.body.mass : 0f; }

        // One pair is reported once, by the body that moves; when both do, by the lighter, which is the one that rings.
        bool Reports(SatieBody self, SatieBody other)
        {
            if (self.handle == SatieNative.None) return false;
            if (other == null || other.handle == SatieNative.None) return true;
            float mine = Mass(self), theirs = Mass(other);
            if (theirs <= 0f) return mine > 0f || self.handle < other.handle;
            if (mine <= 0f) return false;
            if (mine != theirs) return mine < theirs;
            return self.handle < other.handle;
        }

        internal void Entered(SatieBody self, Collision collision)
        {
            if (Contacts == null) return;
            Resolve(self);
            SatieBody other;
            if (collision.gameObject.TryGetComponent(out other)) Resolve(other); else other = null;
            if (!Reports(self, other)) return;
            Vector3 at = self.transform.position, normal = Vector3.up;
            // The closing speed is the relative velocity along the contact normal: friction changing a slide is not an impact.
            float speed = collision.relativeVelocity.magnitude;
            if (collision.contactCount > 0)
            {
                ContactPoint contact = collision.GetContact(0);
                at = contact.point; normal = contact.normal;
                speed = Mathf.Abs(Vector3.Dot(collision.relativeVelocity, normal));
            }
            Contacts.Impact(self.handle, other != null ? other.handle : SatieNative.None, other != null ? other.materialHandle : SatieNative.None, at.x, at.y, at.z, speed, Time.fixedTime);
        }

        internal void Stayed(SatieBody self, Collision collision)
        {
            if (Contacts == null || collision.contactCount == 0) return;
            Resolve(self);
            if (!self.hasBody || self.body.isKinematic) return;
            SatieBody other;
            if (collision.gameObject.TryGetComponent(out other)) Resolve(other); else other = null;
            if (!Reports(self, other)) return;
            ContactPoint contact = collision.GetContact(0);
            Vector3 p = contact.point, n = contact.normal;
            Rigidbody rb = self.body;
            // The velocity of the body's contact point; the part its spin alone gives is the roll.
            Vector3 v = rb.GetPointVelocity(p);
            Vector3 spin = v - rb.GetPointVelocity(rb.worldCenterOfMass);
            Rigidbody against = collision.rigidbody;
            if (against != null) v -= against.GetPointVelocity(p);
            // Across the other surface, with the part along the normal removed.
            float slide = (v - n * Vector3.Dot(v, n)).magnitude;
            float roll = (spin - n * Vector3.Dot(spin, n)).magnitude;
            Contacts.Touching(self.handle, other != null ? other.handle : SatieNative.None, other != null ? other.materialHandle : SatieNative.None, slide, roll, -1.0, Time.fixedTime);
        }

        uint Surface(string name)
        {
            if (string.IsNullOrEmpty(name)) return SatieNative.None;
            uint handle;
            if (surfaces.TryGetValue(name, out handle)) return handle;
            handle = Contacts.Material(name);
            surfaces[name] = handle;
            return handle;
        }

        /// A foot coming down, from a character controller or an animation event: the surface picks the bank, the
        /// walker's speed (m/s over the ground) the level. `body` is the walker's id, for the record.
        public bool Footstep(string body, string surface, Vector3 position, float speed)
        {
            return Contacts != null && Contacts.Footstep(Contacts.Body(body), false, Surface(surface), position.x, position.y, position.z, speed, -1.0, Time.fixedTime);
        }

        /// A landing: `normalSpeed` is how fast the walker came down, m/s. Needs a `land` event in the scene.
        public bool Land(string body, string surface, Vector3 position, float normalSpeed)
        {
            return Contacts != null && Contacts.Footstep(Contacts.Body(body), true, Surface(surface), position.x, position.y, position.z, 0.0, normalSpeed, Time.fixedTime);
        }

        /// A vehicle on wheels, each physics step it is on the ground (WheelCollider raises no collision message):
        /// its speed over the ground, how fast the tires' surface turns, and how fast they slip or lock, all m/s.
        public void Rolling(string body, string surface, float travelSpeed, float wheelSpeed, float skidSpeed)
        {
            if (Contacts != null) Contacts.Touching(Contacts.Body(body), SatieNative.None, Surface(surface), travelSpeed, wheelSpeed, skidSpeed, Time.fixedTime);
        }

        void Update()
        {
            SatieCoreBehaviour now = SatieCoreBehaviour.Instance;
            if (now != host)
            {
                if (host != null) host.Loaded -= Load;
                host = now;
                if (host != null) { host.Loaded += Load; Load(); }
            }
            if (host == null || host.Session == null) return;
            if (Contacts != null && bindTries < 20 && Time.time >= nextBind)
            {
                nextBind = Time.time + 1f;
                bindTries++;
                BindBodies();
            }
            if (occlusion) Probe(host.Session, Time.time);
        }

        // ── Occlusion: Unity's raycast, the web probe's numbers (the table's `occlusion`, written at export) ──

        /// How occluded a source is heard now, 0 clear to 1 (what the rays measured, eased); 0 for a source that is not probed.
        public float Occluded(int source) { return source >= 0 && source < heard.Length ? heard[source] : 0f; }

        void Probe(SatieSession session, float now)
        {
            SatieOcclusionLaw law = table != null ? table.occlusion : null;
            if (law == null || law.rays < 1 || law.sphere.Length < (law.rays - 1) * 3 || !session.CanLevel) return;
            Transform ears = host.ListenerTransform;
            if (ears == null) return;
            float dt = lastProbe < 0f ? 0f : Mathf.Min(law.maxDtS, Mathf.Max(0f, now - lastProbe));
            lastProbe = now;
            float k = law.smoothS > 0f ? 1f - Mathf.Exp(-dt / law.smoothS) : 1f;
            int budget = law.testsPerUpdate;
            Vector3 from = ears.position;
            SatieSourceEntry[] sources = session.Manifest.sources;
            for (int i = 0; i < sources.Length && i < heard.Length; i++)
            {
                float x, y, z;
                if (!session.Probed(i) || !session.SourcePosition(i, out x, out y, out z)) continue;
                Vector3 at = new Vector3(x, y, z);
                // A source that was re-placed is tested now and does not ease from where it was.
                if ((at - lastAt[i]).sqrMagnitude > law.jumpM * law.jumpM) { tested[i] = false; nextAt[i] = 0f; }
                lastAt[i] = at;
                bool first = !tested[i];
                if (now >= nextAt[i] && budget > 0)
                {
                    budget--;
                    if (owner[i] == null && !string.IsNullOrEmpty(sources[i].host)) owner[i] = host.BoundTo(sources[i].host);
                    Test(law, i, from, at, sources[i].radius, owner[i], ears);
                    // The first interval is spread by the golden ratio so sources that appeared together drift apart.
                    created++;
                    float spread = created * 0.618033988749895f;
                    nextAt[i] = now + (first ? law.refreshS * (0.25f + (spread - Mathf.Floor(spread))) : law.refreshS);
                    tested[i] = true;
                }
                if (!tested[i]) continue;
                if (first) { heard[i] = target[i]; loss[i] = targetLoss[i]; }
                else { heard[i] = Ease(heard[i], target[i], k, 0.004f); loss[i] = Ease(loss[i], targetLoss[i], k, 0.05f); }
                if (Mathf.Abs(heard[i] - sentAmount[i]) < 0.01f && Mathf.Abs(loss[i] - sentLoss[i]) < 0.05f && !(heard[i] == 0f && sentAmount[i] != 0f)) continue;
                if (session.Occlusion(i, heard[i], Mathf.Pow(10f, -loss[i] / 20f))) { sentAmount[i] = heard[i]; sentLoss[i] = loss[i]; }
            }
        }

        static float Ease(float value, float to, float k, float snap)
        {
            float next = value + (to - value) * k;
            return Mathf.Abs(to - next) < snap ? to : next;
        }

        // One source: the centre and the sphere's points, each ray stopped short of its end. What blocks a ray gives
        // its material's muffle and loss; a thing with no SatieBody, or a body the table does not list, is generic.
        void Test(SatieOcclusionLaw law, int index, Vector3 from, Vector3 at, float radius, Transform own, Transform ears)
        {
            float r = Mathf.Min(law.maxRadiusM, Mathf.Max(law.minRadiusM, radius));
            float muffle = 0f, lossDb = 0f;
            for (int ray = 0; ray < law.rays; ray++)
            {
                Vector3 to = at;
                if (ray > 0) { int o = (ray - 1) * 3; to = at + new Vector3(law.sphere[o], law.sphere[o + 1], law.sphere[o + 2]) * r; }
                Vector3 d = to - from;
                float length = d.magnitude;
                to = from + d * (length > 2f * law.endMarginM ? 1f - law.endMarginM / length : 0.5f);
                RaycastHit hit;
                if (!Physics.Linecast(from, to, out hit, occluders, QueryTriggerInteraction.Ignore)) continue;
                // The thing the sound comes from does not occlude itself, nor does the listener's own body.
                Transform t = hit.transform;
                if (t == null || (own != null && t.IsChildOf(own)) || t.IsChildOf(ears.root) || ears.IsChildOf(t)) continue;
                SatieOcclusionMaterial m = MaterialOf(law, t);
                if (m == null) continue;
                muffle += m.muffle; lossDb += m.lossDb;
            }
            target[index] = muffle / law.rays;
            targetLoss[index] = lossDb / law.rays;
        }

        SatieOcclusionMaterial MaterialOf(SatieOcclusionLaw law, Transform hit)
        {
            SatieBody marker;
            int found = -1;
            if (hit.TryGetComponent(out marker))
            {
                if (marker.occluder < 0 || marker.generation != generation)
                {
                    marker.occluder = law.materials.Length; // "looked up, not listed"
                    if (table != null)
                        foreach (SatieContactBody b in table.bodyList)
                            if (b.id == marker.Id)
                                for (int i = 0; i < law.materials.Length; i++) if (law.materials[i].name == b.occlusionMaterial) marker.occluder = i;
                    if (Contacts != null) Resolve(marker);
                }
                found = marker.occluder;
            }
            if (found >= 0 && found < law.materials.Length) return law.materials[found];
            for (int i = 0; i < law.materials.Length; i++) if (law.materials[i].name == "generic") return law.materials[i];
            return law.materials.Length > 0 ? law.materials[law.materials.Length - 1] : null;
        }
    }
}
