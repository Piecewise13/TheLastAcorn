// SatieCore.cs: the portable SATIE core from C#. No UnityEngine types here, so the
// same file is compiled and run by the .NET conformance test (tests/Conformance).
// SatieCoreBehaviour.cs is the Unity side: files, the audio callback, transforms.
//
// Threading is the core's contract (docs/contract.md): exactly one thread calls
// the methods that enqueue (the game's main thread), exactly one calls Render
// (the audio callback). The session adds no locks.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Satie.Core
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SatieCommand
    {
        public ulong frame;
        public uint kind, source, slot, sequence;
        public float v0, v1, v2, v3, v4, v5;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SatieStats
    {
        public ulong frame;
        public uint activeVoices, lateCommands, duplicateEvents, droppedVoices, clippedSamples;
    }

    /// One slot of the voice table in object output. A slot is a stable index.
    [StructLayout(LayoutKind.Sequential)]
    public struct SatieVoice
    {
        public uint active, generation, source, flat;
        public float x, y, z, reserved;
    }

    /// One sound the contact layer decided (satie/contacts.h satie_contact_event, 40 bytes).
    [StructLayout(LayoutKind.Sequential)]
    public struct SatieContactEvent
    {
        public uint @event;
        public int surface;
        public uint body, sequence;
        public float gain, x, y, z;
        public double time;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SatieContactSignal { public uint signal; public float value; }

    /// One impact at or above the gate speed, for the game's own consequences.
    [StructLayout(LayoutKind.Sequential)]
    public struct SatieContactHit { public uint body, other; public float speed, reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SatieContactStats { public uint impacts, fired, belowSpeed, debounced, merged, fallbacks, undeclared, steps, overflow; }

    public static class SatieNative
    {
// iOS and WebGL link the core into the player itself.
#if (UNITY_IOS || UNITY_WEBGL) && !UNITY_EDITOR
        const string Library = "__Internal";
#else
        const string Library = "satie_core";
#endif
        public const uint Trigger = 1, Position = 2, Listener = 3, Control = 4, StopSource = 5, StartSource = 6, State = 7, Monitor = 8;
        // ABI 7: a trigger with its own level and emitting body; an occlusion the host measured.
        public const uint TriggerGain = 10, Occlusion = 11;
        /// "No such thing" in the contact layer: an unregistered body, an unnamed material.
        public const uint None = 0xFFFFFFFFu;

        [DllImport(Library)] public static extern uint satie_abi_version();
        [DllImport(Library)] public static extern IntPtr satie_create(byte[] bundle, UIntPtr size, uint outputSampleRate, uint maxVoices, out int result);
        [DllImport(Library)] public static extern IntPtr satie_create(IntPtr bundle, UIntPtr size, uint outputSampleRate, uint maxVoices, out int result);
        [DllImport(Library)] public static extern void satie_destroy(IntPtr runtime);
        [DllImport(Library)] public static extern uint satie_source_count(IntPtr runtime);
        [DllImport(Library)] public static extern uint satie_latency_frames(IntPtr runtime);
        [DllImport(Library)] public static extern int satie_enqueue(IntPtr runtime, ref SatieCommand command);
        [DllImport(Library)] public static extern int satie_render(IntPtr runtime, [In, Out] float[] stereo, uint frames);
        [DllImport(Library)] public static extern int satie_get_stats(IntPtr runtime, out SatieStats stats);
        [DllImport(Library)] public static extern int satie_enable_objects(IntPtr runtime);
        [DllImport(Library)] public static extern uint satie_voice_capacity(IntPtr runtime);
        [DllImport(Library)] public static extern int satie_render_objects(IntPtr runtime, uint frames);
        [DllImport(Library)] public static extern IntPtr satie_voice_block(IntPtr runtime, uint slot);
        [DllImport(Library)] public static extern IntPtr satie_ambient_block(IntPtr runtime);
        [DllImport(Library)] public static extern int satie_get_voices(IntPtr runtime, [In, Out] SatieVoice[] voices, uint capacity);
        [DllImport(Library)] public static extern int satie_get_levels(IntPtr runtime, [In, Out] float[] peaks, uint capacity);
        // ABI 6: a loop source plays a synthesizer program in place of its take.
        [DllImport(Library)] public static extern int satie_attach_synth(IntPtr runtime, uint source, double[] program, UIntPtr count);
        [DllImport(Library)] public static extern int satie_synth_follow(IntPtr runtime, uint source, uint slot, float rest, uint bound, float inMin, float inMax, float outMin, float outMax, float curve);
        // ABI 7: the contact layer (satie/contacts.h). One thread; reports, updates and drains allocate nothing.
        [DllImport(Library)] public static extern IntPtr satie_contacts_create();
        [DllImport(Library)] public static extern void satie_contacts_destroy(IntPtr contacts);
        [DllImport(Library)] public static extern uint satie_contacts_event(IntPtr contacts, string name, string[] surfaces, uint count);
        [DllImport(Library)] public static extern uint satie_contacts_signal(IntPtr contacts, string name);
        [DllImport(Library)] public static extern uint satie_contacts_material(IntPtr contacts, string name);
        [DllImport(Library)] public static extern uint satie_contacts_body(IntPtr contacts, string id, string material, uint sounds, uint wheeled, float fullImpactSpeed, float fullRollSpeed, string impactEvent);
        [DllImport(Library)] public static extern void satie_contacts_remove_body(IntPtr contacts, uint body);
        [DllImport(Library)] public static extern int satie_contacts_impact(IntPtr contacts, uint body, uint other, uint otherMaterial, float x, float y, float z, double speed, double time);
        [DllImport(Library)] public static extern int satie_contacts_touching(IntPtr contacts, uint body, uint other, uint otherMaterial, double slideSpeed, double rollSpeed, double skidSpeed, double time);
        [DllImport(Library)] public static extern uint satie_contacts_footstep(IntPtr contacts, uint body, uint kind, uint surface, float x, float y, float z, double speed, double normalSpeed, double time);
        [DllImport(Library)] public static extern int satie_contacts_update(IntPtr contacts, double time);
        [DllImport(Library)] public static extern uint satie_contacts_events(IntPtr contacts, [In, Out] SatieContactEvent[] events, uint capacity);
        [DllImport(Library)] public static extern uint satie_contacts_signals(IntPtr contacts, [In, Out] SatieContactSignal[] signals, uint capacity);
        [DllImport(Library)] public static extern uint satie_contacts_hits(IntPtr contacts, [In, Out] SatieContactHit[] hits, uint capacity);
        [DllImport(Library)] public static extern uint satie_contacts_warning(IntPtr contacts, [In, Out] byte[] text, uint capacity);
        [DllImport(Library)] public static extern int satie_contacts_get_stats(IntPtr contacts, out SatieContactStats stats);
    }

    // The manifest (satie.portable.bundle/2), as the fields a host needs. Public
    // fields and arrays only: Unity's JsonUtility reads nothing else.
    [Serializable] public class SatieAnswer { public int source; public string host = ""; public string[] surfaces = new string[0]; }
    [Serializable] public class SatieEventEntry { public string name = ""; public SatieAnswer[] answers = new SatieAnswer[0]; }
    [Serializable] public class SatieBinding { public int source, slot; }
    [Serializable] public class SatieSignalEntry { public string name = ""; public float rest; public SatieBinding[] bindings = new SatieBinding[0]; }
    [Serializable] public class SatieHostEntry { public string id = "", @object = ""; public bool hasPosition; public float[] position = new float[3]; public int[] sources = new int[0]; }
    /// One control of a synth loop: where it starts, and the signal that moves it when it follows one.
    [Serializable] public class SatieSynthControl { public float rest = 1; public bool bound; public string signal = ""; public float inMin, inMax = 1, outMin = 1, outMax = 1, curve = 1; }
    /// A synth loop: its program (what Satie's synthesizer plays) and its two controls.
    [Serializable] public class SatieSynthEntry { public int source; public string id = ""; public double[] program = new double[0]; public SatieSynthControl brightness = new SatieSynthControl(), tempo = new SatieSynthControl(); }
    [Serializable] public class SatieSourceEntry { public int index; public string id = "", kind = "", host = "", @event = ""; public bool atListener, spatial, hasPosition; public float radius; public float[] position = new float[3]; }
    // The contact table (satie.contacts/v1, packages/satie-mcp/export-contacts.ts): who can touch or be touched.
    [Serializable] public class SatieContactBody { public string id = "", @object = "", material = "", impactEvent = "", occlusionMaterial = ""; public bool sounds = true, wheeled; public float fullImpactSpeed, fullRollSpeed; }
    /// One class of occluder: the amount (0 to 1) and the level (dB) a fully blocked path takes through it.
    [Serializable] public class SatieOcclusionMaterial { public string name = ""; public float muffle, lossDb; }
    /// The geometric occlusion probe's numbers, computed by the web runtime's OcclusionProbe at export.
    [Serializable]
    public class SatieOcclusionLaw
    {
        public int rays, testsPerUpdate;
        public float refreshS, smoothS, maxDtS, minRadiusM, maxRadiusM, endMarginM, jumpM;
        public float[] sphere = new float[0];
        public SatieOcclusionMaterial[] materials = new SatieOcclusionMaterial[0];
    }
    /// An event's surface texts as the contact law writes them ("metal hard") and, beside each, the bank key the scene stores it under.
    [Serializable] public class SatieContactEventEntry { public string name = ""; public string[] surfaces = new string[0], keys = new string[0]; }
    [Serializable] public class SatieContactSignalEntry { public string name = ""; public bool hasInitial; public float initial; }
    [Serializable]
    public class SatieContactTable
    {
        public string version = "";
        public SatieContactBody[] bodyList = new SatieContactBody[0];
        public SatieContactEventEntry[] eventList = new SatieContactEventEntry[0];
        public SatieContactSignalEntry[] signalList = new SatieContactSignalEntry[0];
        public SatieOcclusionLaw occlusion = new SatieOcclusionLaw();
    }
    [Serializable]
    public class SatieManifest
    {
        public string schema = "", profile = "", bundleSha256 = "", name = "";
        public int abi, sampleRate;
        public SatieSourceEntry[] sources = new SatieSourceEntry[0];
        public string[] states = new string[0];
        public SatieEventEntry[] eventList = new SatieEventEntry[0];
        public SatieSignalEntry[] signalList = new SatieSignalEntry[0];
        public SatieHostEntry[] hostList = new SatieHostEntry[0];
        public SatieSynthEntry[] synthList = new SatieSynthEntry[0];
        public string[] notRendered = new string[0];
    }

    /// One loaded scene. The host's five ideas by name: Event, Signal, State,
    /// MoveHost and Listener, exactly as compiler/session.ts and Godot's SatieWorld
    /// issue them (tests/host_script.json holds all three to the same commands).
    public sealed class SatieSession : IDisposable
    {
        IntPtr runtime;
        SatieManifest manifest;
        readonly Dictionary<string, SatieEventEntry> events = new Dictionary<string, SatieEventEntry>();
        readonly Dictionary<string, SatieSignalEntry> signals = new Dictionary<string, SatieSignalEntry>();
        readonly Dictionary<string, SatieHostEntry> hosts = new Dictionary<string, SatieHostEntry>();
        readonly Dictionary<string, float[]> hostAt = new Dictionary<string, float[]>();
        readonly Dictionary<string, string> hostSurface = new Dictionary<string, string>();
        readonly Dictionary<int, float[]> sourceAt = new Dictionary<int, float[]>();
        readonly Dictionary<int, uint> sequence = new Dictionary<int, uint>();
        // Synth loops the core is synthesizing (the rest play their takes), by the signal each control follows.
        readonly Dictionary<string, List<SatieBinding>> synthSignals = new Dictionary<string, List<SatieBinding>>();
        float[] ears = new float[3];
        long rendered;
        long lastFrame;

        /// Commands the core refused (a full queue, an unknown index). A host shows this; it does not hide it.
        public int Rejected { get; private set; }
        /// When set, every command is stamped with this frame instead of the audio clock (tests and offline renders).
        public long? FrameOverride;
        /// When set, every accepted command is also appended here.
        public List<SatieCommand> Trace;
        public SatieManifest Manifest { get { return manifest; } }
        public int OutputRate { get; private set; }
        /// Frames rendered so far: the audio clock commands are stamped against.
        public long Frame { get { return Interlocked.Read(ref rendered); } }
        /// Synth voices the core synthesizes as they play. A voice not counted here plays its rendered take:
        /// the native library is older than ABI 6, or the core refused its program.
        public int LiveSynths { get; private set; }
        /// Why a synth voice plays its take, one line per voice; empty when all are live.
        public readonly List<string> SynthNotes = new List<string>();
        public int LatencyFrames { get { return runtime == IntPtr.Zero ? 0 : (int)SatieNative.satie_latency_frames(runtime); } }

        public SatieSession(byte[] bundle, SatieManifest manifest, int outputRate, int maxVoices = 64)
        {
            if (bundle == null || manifest == null) throw new ArgumentNullException();
            GCHandle pin = GCHandle.Alloc(bundle, GCHandleType.Pinned);
            try { Open(pin.AddrOfPinnedObject(), bundle.Length, manifest, outputRate, maxVoices); }
            finally { pin.Free(); }
        }

        /// The same from memory the host already holds (Unity: TextAsset.GetData), so a large bundle is
        /// not copied into a managed array first. The core copies what it keeps; the memory can go after.
        public SatieSession(IntPtr bundle, int size, SatieManifest manifest, int outputRate, int maxVoices = 64)
        {
            if (bundle == IntPtr.Zero || size <= 0 || manifest == null) throw new ArgumentNullException();
            Open(bundle, size, manifest, outputRate, maxVoices);
        }

        void Open(IntPtr bundle, int size, SatieManifest manifest, int outputRate, int maxVoices)
        {
            if (manifest.schema != "satie.portable.bundle/2" || manifest.profile != "satie.portable.scene/2" || manifest.abi != 2)
                throw new InvalidOperationException("Satie: not a scene-profile manifest (" + manifest.schema + ", " + manifest.profile + ")");
            uint abi = SatieNative.satie_abi_version();
            if (abi < 3) throw new InvalidOperationException("Satie: the native library is older than ABI 3");
            Abi = (int)abi;
            CanMonitor = abi >= 4;
            // The manifest's indices are only meaningful for the exact bundle it was written with.
            if (!string.Equals(Sha256(bundle, size), manifest.bundleSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Satie: the bundle does not match its manifest (hash differs)");
            int result;
            runtime = SatieNative.satie_create(bundle, (UIntPtr)(uint)size, (uint)outputRate, (uint)maxVoices, out result);
            if (runtime == IntPtr.Zero) throw new InvalidOperationException("Satie: the core refused the bundle (result " + result + ")");
            if (SatieNative.satie_source_count(runtime) != manifest.sources.Length)
            {
                Dispose();
                throw new InvalidOperationException("Satie: source count differs between bundle and manifest");
            }
            this.manifest = manifest;
            OutputRate = outputRate;
            AttachSynths(abi);
            foreach (SatieEventEntry e in manifest.eventList) events[e.name] = e;
            foreach (SatieSignalEntry s in manifest.signalList) signals[s.name] = s;
            // A source takes a measured occlusion when it has a place and no signal drives its occlusion.
            probed = new bool[manifest.sources.Length];
            foreach (SatieSourceEntry e in manifest.sources) if (e.index >= 0 && e.index < probed.Length) probed[e.index] = e.spatial && !e.atListener;
            foreach (SatieSignalEntry s in manifest.signalList)
                foreach (SatieBinding b in s.bindings) if (b.slot == 3 && b.source >= 0 && b.source < probed.Length) probed[b.source] = false;
            foreach (SatieHostEntry h in manifest.hostList)
            {
                hosts[h.id] = h;
                if (!h.hasPosition) continue;
                hostAt[h.id] = h.position;
                foreach (int s in h.sources) sourceAt[s] = h.position;
            }
        }

        /// Hand each synth loop's program to the core. A voice the core does not take keeps playing its take.
        void AttachSynths(uint abi)
        {
            if (manifest.synthList == null || manifest.synthList.Length == 0) return;
            if (abi < 6)
            {
                SynthNotes.Add("The native library is older than ABI 6: " + manifest.synthList.Length + " synth voice(s) play their rendered takes.");
                return;
            }
            foreach (SatieSynthEntry e in manifest.synthList)
            {
                int attached;
                try { attached = SatieNative.satie_attach_synth(runtime, (uint)e.source, e.program, (UIntPtr)e.program.Length); }
                catch (EntryPointNotFoundException) { SynthNotes.Add("The native library has no synthesizer: synth voices play their rendered takes."); return; }
                if (attached != 0) { SynthNotes.Add(e.id + ": the core refused its program (result " + attached + "); it plays its rendered take."); continue; }
                Follow(e, 4, e.brightness);
                Follow(e, 5, e.tempo);
                LiveSynths++;
            }
        }

        void Follow(SatieSynthEntry e, int slot, SatieSynthControl c)
        {
            int set = SatieNative.satie_synth_follow(runtime, (uint)e.source, (uint)slot, c.rest, c.bound ? 1u : 0u, c.inMin, c.inMax, c.outMin, c.outMax, c.curve);
            if (set != 0) { SynthNotes.Add(e.id + ": the core refused a control (slot " + slot + ", result " + set + ")."); return; }
            if (!c.bound || string.IsNullOrEmpty(c.signal)) return;
            List<SatieBinding> list;
            if (!synthSignals.TryGetValue(c.signal, out list)) synthSignals[c.signal] = list = new List<SatieBinding>();
            list.Add(new SatieBinding { source = e.source, slot = slot });
        }

        static string Sha256(IntPtr data, int size)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] piece = new byte[65536];
                for (int at = 0; at < size; at += piece.Length)
                {
                    int count = Math.Min(piece.Length, size - at);
                    Marshal.Copy(IntPtr.Add(data, at), piece, 0, count);
                    sha.TransformBlock(piece, 0, count, null, 0);
                }
                sha.TransformFinalBlock(piece, 0, 0);
                StringBuilder hex = new StringBuilder(64);
                foreach (byte b in sha.Hash) hex.Append(b.ToString("x2"));
                return hex.ToString();
            }
        }

        long Stamp()
        {
            if (FrameOverride.HasValue) return FrameOverride.Value;
            // The next block boundary. A command that arrives after it is applied at once and counted late by the core.
            lastFrame = Math.Max(lastFrame, Frame);
            return lastFrame;
        }

        bool Send(uint kind, int source, int slot, uint seq, float v0 = 0, float v1 = 0, float v2 = 0, float v3 = 0, float v4 = 0, float v5 = 0)
        {
            if (runtime == IntPtr.Zero) return false;
            SatieCommand c = new SatieCommand { frame = (ulong)Stamp(), kind = kind, source = (uint)source, slot = (uint)slot, sequence = seq, v0 = v0, v1 = v1, v2 = v2, v3 = v3, v4 = v4, v5 = v5 };
            if (SatieNative.satie_enqueue(runtime, ref c) != 0) { Rejected++; return false; }
            if (Trace != null) Trace.Add(c);
            return true;
        }

        /// The ears: position and the unit vector pointing to the listener's right.
        public void Listener(float x, float y, float z, float rightX = 1, float rightY = 0, float rightZ = 0)
        {
            ears = new[] { x, y, z };
            Send(SatieNative.Listener, 0, 0, 0, x, y, z, rightX, rightY, rightZ);
            PublishDistance();
        }

        public bool HasHost(string host) { return host != null && hosts.ContainsKey(host); }

        public void MoveHost(string host, float x, float y, float z)
        {
            SatieHostEntry h;
            if (host == null || !hosts.TryGetValue(host, out h)) throw new ArgumentException("Unknown host " + host);
            float[] p = { x, y, z };
            hostAt[host] = p;
            foreach (int source in h.sources) { sourceAt[source] = p; Send(SatieNative.Position, source, 0, 0, x, y, z); }
            PublishDistance();
        }

        /// The material under a host now. Set it before the event that reads it.
        public void SetHostSurface(string host, string surface) { hostSurface[host] = (surface ?? "").ToLowerInvariant(); }

        /// A continuous control: every bound source receives the raw value. False for a signal the scene does not follow.
        public bool Signal(string name, float value)
        {
            if (name == null) return false;
            bool followed = false;
            SatieSignalEntry s;
            if (signals.TryGetValue(name, out s))
            {
                foreach (SatieBinding b in s.bindings) Send(SatieNative.Control, b.source, b.slot, 0, value);
                followed = true;
            }
            // A live synth voice's brightness and tempo take the same raw value.
            List<SatieBinding> synths;
            if (synthSignals.TryGetValue(name, out synths))
            {
                foreach (SatieBinding b in synths) Send(SatieNative.Control, b.source, b.slot, 0, value);
                followed = true;
            }
            return followed;
        }

        /// True when the native library has the mixer's calls (ABI 4): Monitor and Levels.
        public bool CanMonitor { get; private set; }
        /// The native library's ABI.
        public int Abi { get; private set; }
        /// True when the native library takes a trigger's own level and a measured occlusion (ABI 7).
        /// With an older library every event plays at full level and Occlusion sends nothing.
        public bool CanLevel { get { return Abi >= 7; } }
        bool[] probed = new bool[0];

        /// Whether Occlusion may be sent for a source: it has a place and no signal drives its occlusion.
        public bool Probed(int source) { return CanLevel && source >= 0 && source < probed.Length && probed[source]; }

        /// An occlusion the game measured for one source (its own raycast): amount 0 clear to 1 behind a wall, and the
        /// share of level the blocking material lets through (1 when only an amount is known). The authored occlusion
        /// is a floor under it. False when the source takes none or the library is older than ABI 7.
        public bool Occlusion(int source, float amount, float through = 1f)
        {
            if (!Probed(source)) return false;
            return Send(SatieNative.Occlusion, source, 0, 0, Math.Min(1f, Math.Max(0f, amount)), Math.Min(1f, Math.Max(0f, through)));
        }

        /// Where a source is now: its host's place, else where the script placed it. False for a source with no place (a bed, a hostless event).
        public bool SourcePosition(int source, out float x, out float y, out float z)
        {
            float[] p;
            x = y = z = 0;
            if (!sourceAt.TryGetValue(source, out p))
            {
                // No host carries it: where the script placed it, when it did.
                if (source < 0 || source >= manifest.sources.Length) return false;
                SatieSourceEntry e = manifest.sources[source];
                if (!e.hasPosition || e.position == null || e.position.Length < 3) return false;
                p = e.position;
            }
            x = p[0]; y = p[1]; z = p[2];
            return true;
        }

        /// A mixer's audition gain on everything one source plays (0 to 4, 1 = as written). Not part of the scene.
        public bool Monitor(int source, float gain)
        {
            if (!CanMonitor || source < 0 || source >= manifest.sources.Length) return false;
            return Send(SatieNative.Monitor, source, 0, 0, Math.Min(4f, Math.Max(0f, gain)));
        }

        /// Audio thread: the peak each source reached in the last render call, linear, one per manifest source.
        public bool Levels(float[] peaks)
        {
            return CanMonitor && runtime != IntPtr.Zero && peaks != null && peaks.Length >= manifest.sources.Length
                && SatieNative.satie_get_levels(runtime, peaks, (uint)peaks.Length) == 0;
        }

        /// Where a host is now: the manifest's place until the game moves it. False for a host with no place.
        public bool HostPosition(string host, out float x, out float y, out float z)
        {
            float[] p;
            x = y = z = 0;
            if (host == null || !hostAt.TryGetValue(host, out p)) return false;
            x = p[0]; y = p[1]; z = p[2];
            return true;
        }

        /// The mode the game is in; null or empty for none.
        public bool State(string name)
        {
            int index = string.IsNullOrEmpty(name) ? -1 : Array.IndexOf(manifest.states, name);
            if (!string.IsNullOrEmpty(name) && index < 0) return false;
            return Send(SatieNative.State, 0, index + 1, 0);
        }

        /// An event: from a host (its voices and hostless ones answer, at the host), or at a place, or at the ears.
        /// Returns how many voices were sent a trigger.
        public int Event(string name, string host = null, string surface = null, float[] position = null)
        {
            return Fire(name, host, string.IsNullOrEmpty(surface) ? null : surface.ToLowerInvariant(), position != null,
                position != null ? position[0] : 0f, position != null ? position[1] : 0f, position != null ? position[2] : 0f, false, 1f, 0);
        }

        /// An event with a level of its own (0 to 1) and the body it comes from (a whole number from 1; 0 for none):
        /// a physical impact. The source's cooldown is then kept per body. With a library older than ABI 7 it plays
        /// at full level, as Event does.
        public int EventLevelled(string name, string host, string surface, float[] position, float gain, uint body = 0)
        {
            return Fire(name, host, string.IsNullOrEmpty(surface) ? null : surface.ToLowerInvariant(), position != null,
                position != null ? position[0] : 0f, position != null ? position[1] : 0f, position != null ? position[2] : 0f, true, gain, body);
        }

        /// The same at a place, for a caller that fires every physics step: `surfaceKey` is the bank key exactly as
        /// the manifest has it (null for none), and nothing is allocated.
        public int EventAt(string name, string surfaceKey, float x, float y, float z, float gain, uint body)
        {
            return Fire(name, null, surfaceKey, true, x, y, z, true, gain, body);
        }

        int Fire(string name, string host, string surf, bool placed, float x, float y, float z, bool levelled, float gain, uint body)
        {
            SatieEventEntry e;
            if (name == null || !events.TryGetValue(name, out e)) return 0;
            string known;
            if (surf == null && !string.IsNullOrEmpty(host) && hostSurface.TryGetValue(host, out known)) surf = known;
            int fired = 0;
            foreach (SatieAnswer a in e.answers)
            {
                if (!string.IsNullOrEmpty(host) && !string.IsNullOrEmpty(a.host) && a.host != host) continue;
                float wx = x, wy = y, wz = z;
                if (!placed)
                {
                    float[] where;
                    string from = !string.IsNullOrEmpty(a.host) ? a.host : host;
                    if (string.IsNullOrEmpty(from) || !hostAt.TryGetValue(from, out where)) where = ears;
                    wx = where[0]; wy = where[1]; wz = where[2];
                }
                int bank = string.IsNullOrEmpty(surf) ? 0 : Array.IndexOf(a.surfaces, surf) + 1;
                uint seq;
                sequence.TryGetValue(a.source, out seq);
                sequence[a.source] = ++seq;
                bool sent = levelled && CanLevel
                    ? Send(SatieNative.TriggerGain, a.source, bank, seq, wx, wy, wz, Math.Min(1f, Math.Max(0f, gain)), Math.Min(body, 16777215u))
                    : Send(SatieNative.Trigger, a.source, bank, seq, wx, wy, wz);
                if (sent) fired++;
            }
            return fired;
        }

        /// True when the scene answers an event of this name.
        public bool HasEvent(string name) { return name != null && events.ContainsKey(name); }
        /// True when a sound (or a live synth control) follows a signal of this name.
        public bool HasSignal(string name) { return name != null && (signals.ContainsKey(name) || synthSignals.ContainsKey(name)); }

        void PublishDistance()
        {
            SatieSignalEntry d;
            if (!signals.TryGetValue("distance", out d)) return;
            foreach (SatieBinding b in d.bindings)
            {
                float[] p;
                if (!sourceAt.TryGetValue(b.source, out p)) continue;
                float dx = p[0] - ears[0], dy = p[1] - ears[1], dz = p[2] - ears[2];
                Send(SatieNative.Control, b.source, b.slot, 0, (float)Math.Sqrt(dx * dx + dy * dy + dz * dz));
            }
        }

        /// The audio callback: interleaved stereo, any number of frames. Allocates nothing after the first call of a given size.
        public bool Render(float[] stereo, int frames)
        {
            if (runtime == IntPtr.Zero || stereo == null || frames <= 0 || stereo.Length < frames * 2) return false;
            if (frames <= 4096)
            {
                if (SatieNative.satie_render(runtime, stereo, (uint)frames) != 0) return false;
                Interlocked.Add(ref rendered, frames);
                return true;
            }
            // The core takes at most 4096 frames a call and writes from the start of the array it is given.
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(4096, frames - done);
                if (scratch == null || scratch.Length != n * 2) scratch = new float[n * 2];
                if (SatieNative.satie_render(runtime, scratch, (uint)n) != 0) return false;
                Array.Copy(scratch, 0, stereo, done * 2, n * 2);
                Interlocked.Add(ref rendered, n);
                done += n;
            }
            return true;
        }
        float[] scratch;

        // ── Object output: the core decides what sounds and how loud, the engine gives each voice its direction ──

        /// Choose object output. Call once, off the audio thread, before the first render.
        public bool EnableObjects()
        {
            if (runtime == IntPtr.Zero || SatieNative.satie_enable_objects(runtime) != 0) return false;
            VoiceSlots = (int)SatieNative.satie_voice_capacity(runtime);
            return true;
        }
        /// Voice slots in object output (0 until EnableObjects). One engine audio source per slot.
        public int VoiceSlots { get; private set; }

        /// Audio thread: render the next block (1 to 4096 frames) into the core's own streams.
        public bool RenderObjects(int frames)
        {
            if (runtime == IntPtr.Zero || VoiceSlots == 0 || frames <= 0 || frames > 4096) return false;
            if (SatieNative.satie_render_objects(runtime, (uint)frames) != 0) return false;
            Interlocked.Add(ref rendered, frames);
            return true;
        }
        /// Audio thread: the last block of one voice slot, mono, already levelled and distance-attenuated.
        public void CopyVoice(int slot, float[] mono, int frames) { Marshal.Copy(SatieNative.satie_voice_block(runtime, (uint)slot), mono, 0, frames); }
        /// Audio thread: the last block of the ambient stream (beds and flat voices), interleaved stereo.
        public void CopyAmbient(float[] stereo, int frames) { Marshal.Copy(SatieNative.satie_ambient_block(runtime), stereo, 0, frames * 2); }
        /// Audio thread: which sound each slot holds and where it is.
        public bool Voices(SatieVoice[] table) { return runtime != IntPtr.Zero && table != null && SatieNative.satie_get_voices(runtime, table, (uint)table.Length) == 0; }

        /// Audio thread only, or after it has stopped.
        public SatieStats Stats()
        {
            SatieStats s;
            if (runtime == IntPtr.Zero) return new SatieStats();
            SatieNative.satie_get_stats(runtime, out s);
            return s;
        }

        /// Stop the audio callback before disposing: the core has no concurrent destroy.
        public void Dispose()
        {
            if (runtime == IntPtr.Zero) return;
            SatieNative.satie_destroy(runtime);
            runtime = IntPtr.Zero;
        }
    }

    /// The contact layer for one loaded scene: the law between a physics engine and sound, which lives in the
    /// native core (satie/contacts.h; the same law and numbers as the web runtime's ContactAudio). An engine adapter
    /// reports what its solver resolved; this hands the core's decisions to the session: an impact becomes an event
    /// at the impact's level, a slide or a roll becomes a signal. No UnityEngine type, so the .NET tests run it.
    ///
    /// One thread (the physics thread, which is also the session's producer). Impact, Touching, Footstep and Update
    /// allocate nothing once the bodies are registered.
    public sealed class SatieContacts : IDisposable
    {
        /// True when the native library has the contact layer (ABI 7).
        public static bool Available
        {
            get
            {
                try { return SatieNative.satie_abi_version() >= 7; }
                catch (DllNotFoundException) { return false; }
                catch (EntryPointNotFoundException) { return false; }
            }
        }

        IntPtr native;
        readonly SatieSession session;
        string[] eventNames = new string[0];
        string[][] eventKeys = new string[0][];
        string[] signalNames = new string[0];
        readonly Dictionary<string, uint> bodies = new Dictionary<string, uint>();
        readonly Dictionary<string, uint> materials = new Dictionary<string, uint>();
        readonly SatieContactEvent[] fired = new SatieContactEvent[64];
        readonly SatieContactSignal[] sent = new SatieContactSignal[64];
        readonly SatieContactHit[] hits = new SatieContactHit[64];
        readonly byte[] text = new byte[512];

        /// Each distinct problem once: an event the scene does not declare, a material with no bank, a signal nothing follows.
        public Action<string> Warning;
        /// An impact at or above the gate speed, for the game's own consequences (a crate that breaks): the body's
        /// handle, the other's (SatieNative.None when it is not registered) and the closing speed in m/s.
        public Action<uint, uint, float> Hit;

        /// `table` may be null: then the scene's own events and signals are declared and the game registers its bodies.
        public SatieContacts(SatieSession session, SatieContactTable table)
        {
            if (session == null) throw new ArgumentNullException("session");
            if (!Available) throw new InvalidOperationException("Satie: the native library is older than ABI 7 and has no contact layer");
            this.session = session;
            native = SatieNative.satie_contacts_create();
            if (native == IntPtr.Zero) throw new InvalidOperationException("Satie: the contact layer could not be created");
            // The contract's surface texts when the table has them; else what the compiled scene has banks for.
            if (table != null)
                foreach (SatieContactEventEntry e in table.eventList)
                    if (session.HasEvent(e.name)) Declare(e.name, e.surfaces, e.keys);
            foreach (SatieEventEntry e in session.Manifest.eventList)
            {
                if (Array.IndexOf(eventNames, e.name) >= 0) continue;
                List<string> union = new List<string>();
                foreach (SatieAnswer a in e.answers) foreach (string surface in a.surfaces) if (!union.Contains(surface)) union.Add(surface);
                Declare(e.name, union.ToArray(), union.ToArray());
            }
            foreach (SatieSignalEntry s in session.Manifest.signalList) DeclareSignal(s.name);
            if (table == null) return;
            foreach (SatieContactSignalEntry s in table.signalList) if (session.HasSignal(s.name)) DeclareSignal(s.name);
            foreach (SatieContactBody b in table.bodyList) Register(b.id, b.material, b.sounds, b.wheeled, b.fullImpactSpeed, b.fullRollSpeed, b.impactEvent);
        }

        void Declare(string name, string[] surfaces, string[] keys)
        {
            uint index = SatieNative.satie_contacts_event(native, name, surfaces, (uint)surfaces.Length);
            if (index == SatieNative.None) return;
            if (index >= eventNames.Length) { Array.Resize(ref eventNames, (int)index + 1); Array.Resize(ref eventKeys, (int)index + 1); }
            eventNames[index] = name;
            eventKeys[index] = keys != null && keys.Length == surfaces.Length ? keys : surfaces;
        }

        void DeclareSignal(string name)
        {
            uint index = SatieNative.satie_contacts_signal(native, name);
            if (index == SatieNative.None) return;
            if (index >= signalNames.Length) Array.Resize(ref signalNames, (int)index + 1);
            signalNames[index] = name;
        }

        /// Register or replace a body. `fullImpactSpeed` and `fullRollSpeed` 0 = the law's. Returns its handle.
        public uint Register(string id, string material, bool sounds = true, bool wheeled = false, float fullImpactSpeed = 0f, float fullRollSpeed = 0f, string impactEvent = null)
        {
            if (native == IntPtr.Zero || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(material)) return SatieNative.None;
            uint handle = SatieNative.satie_contacts_body(native, id, material, sounds ? 1u : 0u, wheeled ? 1u : 0u, fullImpactSpeed, fullRollSpeed, string.IsNullOrEmpty(impactEvent) ? null : impactEvent);
            if (handle != SatieNative.None) bodies[id] = handle;
            return handle;
        }

        public void Remove(string id)
        {
            uint handle;
            if (native == IntPtr.Zero || id == null || !bodies.TryGetValue(id, out handle)) return;
            SatieNative.satie_contacts_remove_body(native, handle);
            bodies.Remove(id);
        }

        /// A registered body's handle, or SatieNative.None.
        public uint Body(string id)
        {
            uint handle;
            return id != null && bodies.TryGetValue(id, out handle) ? handle : SatieNative.None;
        }

        /// A material's handle, for the reports that carry one. Look it up once and keep it; the first call for a name allocates.
        public uint Material(string name)
        {
            if (native == IntPtr.Zero || string.IsNullOrEmpty(name)) return SatieNative.None;
            uint handle;
            if (materials.TryGetValue(name, out handle)) return handle;
            handle = SatieNative.satie_contacts_material(native, name);
            materials[name] = handle;
            return handle;
        }

        /// One resolved collision: `speed` is the closing speed along the contact normal, m/s. `other` is the other
        /// body's handle when it is registered, else SatieNative.None with `otherMaterial`. Decided at the next Update.
        public void Impact(uint body, uint other, uint otherMaterial, float x, float y, float z, double speed, double time)
        {
            if (native != IntPtr.Zero) SatieNative.satie_contacts_impact(native, body, other, otherMaterial, x, y, z, speed, time);
        }

        /// Each physics step while two things stay in contact. `skidSpeed` is read for a wheeled body only (negative = not known).
        public void Touching(uint body, uint other, uint otherMaterial, double slideSpeed, double rollSpeed, double skidSpeed, double time)
        {
            if (native != IntPtr.Zero) SatieNative.satie_contacts_touching(native, body, other, otherMaterial, slideSpeed, rollSpeed, skidSpeed, time);
        }

        /// A foot coming down. `normalSpeed` negative = not known. Sent at the next Update.
        public bool Footstep(uint body, bool land, uint surface, float x, float y, float z, double speed, double normalSpeed, double time)
        {
            return native != IntPtr.Zero && SatieNative.satie_contacts_footstep(native, body, land ? 1u : 0u, surface, x, y, z, speed, normalSpeed, time) != 0;
        }

        /// Once per physics step, after the reports: the core decides, and its decisions go to the session.
        public void Update(double time)
        {
            if (native == IntPtr.Zero) return;
            SatieNative.satie_contacts_update(native, time);
            uint n;
            while ((n = SatieNative.satie_contacts_hits(native, hits, (uint)hits.Length)) > 0)
            {
                if (Hit == null) continue;
                for (int i = 0; i < n; i++) Hit(hits[i].body, hits[i].other, hits[i].speed);
            }
            while ((n = SatieNative.satie_contacts_events(native, fired, (uint)fired.Length)) > 0)
                for (int i = 0; i < n; i++)
                {
                    SatieContactEvent e = fired[i];
                    if (e.@event >= eventNames.Length) continue;
                    string[] keys = eventKeys[e.@event];
                    // The emitting body keys the core's cooldown; 0 is "no body".
                    session.EventAt(eventNames[e.@event], e.surface >= 0 && e.surface < keys.Length ? keys[e.surface] : null, e.x, e.y, e.z, e.gain, e.body == SatieNative.None ? 0u : e.body + 1u);
                }
            while ((n = SatieNative.satie_contacts_signals(native, sent, (uint)sent.Length)) > 0)
                for (int i = 0; i < n; i++)
                    if (sent[i].signal < signalNames.Length) session.Signal(signalNames[sent[i].signal], sent[i].value);
            while ((n = SatieNative.satie_contacts_warning(native, text, (uint)text.Length)) > 0)
                if (Warning != null) Warning(Encoding.UTF8.GetString(text, 0, (int)n));
        }

        public SatieContactStats Stats()
        {
            SatieContactStats stats;
            if (native == IntPtr.Zero) return new SatieContactStats();
            SatieNative.satie_contacts_get_stats(native, out stats);
            return stats;
        }

        public void Dispose()
        {
            if (native == IntPtr.Zero) return;
            SatieNative.satie_contacts_destroy(native);
            native = IntPtr.Zero;
        }
    }
}
