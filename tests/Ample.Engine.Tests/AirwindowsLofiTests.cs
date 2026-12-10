using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// The lo-fi models of the bitcrusher block (BitGlitter and the others of Airwindows). The reference hashes come from the unmodified <c>processDoubleReplacing</c> of each plugin,
/// compiled with g++ 13 (-O0 and -O2, -ffp-contract=off) against a stand-in of the VST header, fed the signal of <see cref="AirwindowsSaturationTests.Signal"/> in one block
/// (40000 frames, a hash over the bits of every output double). The same signal and hashes are in web/lib/test/clientside-lofi.test.mjs.
/// </summary>
[Trait("Category", "Effects")]
public sealed class AirwindowsLofiTests
{
    internal static (double[] Left, double[] Right) Run(string model, int rate, double[] knobs)
    {
        (double[] l, double[] r) = AirwindowsSaturationTests.Signal(AirwindowsSaturationTests.Frames);
        AirwindowsLofi core = new(model, rate, knobs);
        for (int n = 0; n < l.Length; n++) core.Next(ref l[n], ref r[n]);
        return (l, r);
    }

    internal static ulong Hash(double[] l, double[] r)
    {
        ulong h = 0xcbf29ce484222325UL;
        for (int n = 0; n < l.Length; n++)
        {
            foreach (double d in new[] { l[n], r[n] })
            {
                ulong u = (ulong)BitConverter.DoubleToInt64Bits(d);
                for (int i = 0; i < 8; i++)
                {
                    h ^= (u >> (8 * i)) & 255;
                    h *= 0x100000001b3UL;
                }
            }
        }

        return h;
    }

    internal static double[] Knobs(string model, string text) =>
        text.Length == 0 ? [.. AirwindowsLofi.Defaults(model)] : [.. text.Split(' ').Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture))];

    public static TheoryData<string, int, string, string> Cases => new()
    {
        { "bitglitter", 44100, "", "5543c17a4e984847" },
        { "bitglitter", 48000, "", "5543c17a4e984847" },
        { "bitglitter", 44100, "0.5 1 0.5 1", "935e92d5fa33a7e4" },
        { "bitglitter", 96000, "0.5 0.6 0.5 1", "8df56ec4da228eb4" },
        { "bitglitter", 44100, "0.5 0.2 0.5 0.4", "b42460a63bf7f3a0" },
        { "derez5", 44100, "", "f3f5d71f77693da1" },
        { "derez5", 44100, "0.8 0.9 0.3 0.6 0.3 0.9", "1e4044b0d54a0fd9" },
        { "derez5", 48000, "0.5 0.5 0.5 0.5 0.5 0.8", "66064ad7b45d5c3d" },
        { "derez5", 44100, "0.2 1 0 1 0 1", "52c6777a64b2c44a" },
        { "derez5", 96000, "0.7 0.7 0.1 0.4 0.6 1", "ac3359aa484052cf" },
        { "derez5", 44100, "1 1 0 0.5 0 1", "7791fe023a8bc58d" },
        { "derez5", 44100, "1 1 0 1 0.5 1", "5f6cd1ed437305ab" },
        { "derez5", 48000, "0.9 0.4 0.8 0.3 0.2 1", "068de7abfa3280d6" },
        { "derez5", 44100, "0.4 0.2 0.6 0.7 0.8 0.5", "86fb046d345e5a6b" },
        { "derez5", 88200, "0.6 0.3 0.4 0.2 0.1 0.7", "1085bb8365469b1b" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_model_gives_the_bits_of_the_plugin(string model, int rate, string knobs, string expected)
    {
        (double[] l, double[] r) = Run(model, rate, Knobs(model, knobs));
        Assert.Equal(expected, Hash(l, r).ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
    }

    // The sine and the power of the input and output knobs come from EngineMath (the same bits on every machine), a few units in the last place from the C library the plugin
    // was compiled against; where the knobs make a difference of that size, the hash is the one of this code and of the JavaScript twin (equal to each other), and the plugin's
    // own output at every 2003rd frame (both sides, the bits of the doubles) is met within 1e-14 (measured over all 40000 frames: at most 7e-18, 4.4e-16 and 1.1e-16; the
    // quantising step of the plugin is 1.7e-3, so no step was taken the other way).
    private static readonly string[] BitGlitterA =
    [
        "bfd26aa672ad8000 bf9ecc0014880000 bfaaa18632f2ba24 3fdee9f80ba4fe00 bfbed133df64e68e bfac286e9f9e733b 3f8982c619e1ab34 bf77eb7ebb8920dc",
        "3f7a778597b151de 3f5d9461849047f4 3fd423dd55762b8d bfe29c60e522b12d bfd6c90781c923a2 3fca8cfe635a3e94 bfa34eb8ad540ade bfcff531d8324116",
        "bfb87417c1f55945 bfcc1a4b8f37f1c4 bf867570a089d309 3f6cdc38e8739f3c 3f7edaca096fdf0d 3f7318802f892dae bfb7400bbd80b49e 3fea5bfd37357260",
        "3fba9b4949f06082 bfd3f02493f5e54c bfda20bd3e7a859a 3fd5cc12133c3e53 3fb7120a82301fee 3fc3e4dc7f03e31e bf91126fd2c6100a bf931eda9f111192",
        "3f76c01a4b835062 3f86a379a1072dd2 bfe25c56339d0b5e 3fd1aa1cc1463695 3fdf52be72dcf337 3fd509d071a57d91 3fd7615795783a10 3fd16b17f90d2430",
    ];

    private static readonly string[] BitGlitterB =
    [
        "bfc88e331aa50000 bf9487ffeb780000 3fdab4503f0a856e bfcb14a0ecce414a bfb01f47747ec6d3 3fc7e6fbf2b2ad15 bf8d48150f3e63d9 bf8383e1223caa60",
        "3f8076a9ecad0638 3f84084b17d90aaa 3fd4478d4206d8ab bfe30cf092f27bb2 bfdd064b9d141272 bfcd81307c4085d6 3fd90898fb7bb71c bfc4df595b5df61c",
        "3fb096e2bdf5137e bfb2d3b57e4aa4d6 bf9973619b825816 3f6ace76613e909c 3f837b04b5815da0 3f7d449e45515da0 bfc0ff555fc8b080 3feee8ab4c02725b",
        "bfca4d56a1263f62 bfdf1b3971447679 3fa3605a7da54ab8 3fb9173ac68bc692 bf6b68908d582270 3fd57c91279b453c 3f8f20194da7a9f0 bf9d665f94da8602",
        "bf837757ec39b099 bf5338a334655300 bfe2b58bd692ba43 3fd150d21844f829 3fcbc4215f788596 bfe4219b42b16b7a 3fc860786422daca bf990b1d6ad1e884",
    ];

    private static readonly string[] BitGlitterC =
    [
        "bfdeb1c000000000 bfa9aa0000000000 bfcbf233d14f5d9a 3fd7a12da81da2d5 3fa5a1a0e4e83594 bfa7e25f1b17ca6c 3f8eafb49dc65811 bf5602d55bb3bf04",
        "3f814e1e9dc56683 3f8df51a58c94b23 3fcc561061eb7ce9 bfd3c30830f5be74 3fd49a14ce92ff5e bfc426854e176588 bfc705e8393a0d65 bfca86acfbc0ef0a",
        "bfbf34ca44453576 3fc988522c45a9fa bf8b61fa92f15f08 bf4fc10a16130560 3f7c81c2ac0bfe04 3f8013f2d28e442a bfb618c3413e88c1 3fdf7f76be97b12e",
        "bfced4539b021e98 bfe07114e6c087a6 bfd3440be362f94e bfcb74037d012200 bfb87ee0b296cc53 3fd2659c5d4e1a97 3f95351c6a2bdea8 bf8ba3351e74fe2b",
        "3f71e8b9316954a9 3f9b64fd019860ec bfd1f59e08e00f7f 3fc77b3c11c01efe 3fe02fbfec270b65 3fd08953ea41ae95 3fccefe8393a0d65 3fc9c0829c308ee6",
    ];

    private static readonly string[] PockeyA =
    [
        "0000000000000000 bfaa9dbd8ffd5219 3feab320cd35c9db 3fec96baebae737e 3fd2bb93fcf351bf bfd0af856a438b79 3f8ca2540a16b3f2 bf2674e48451d6c0",
        "3f823970bbf388a4 3f973adfcb6dd7e2 3fd54993d6b90272 bfe07c7449833815 3fe7e98026904e39 bfe4afca8e2383c2 3fe06fa8fccb986e bfe2a7734a38214a",
        "bfd155a74a2cba7e bfb02463498049fb bf6dcd98ab1a7614 3f56debc47850f04 bf852cfbea5eea06 bf7134fa2d4709f0 bfb08702d95d294e 3febffb9492cfd82",
        "bfd3aab4ca1b4251 bfe2d7118511b59d 3fef8b2653d8d2ad 3fd389766c0de81f bfccdb0c094ae578 3fdde6a24bccf088 3f7a156928c07f88 bf50474957908020",
        "3f844d96e1c92458 3f9b79cca3a0d073 bfdd8caf6baa3020 3fd09df9b9b8d251 3fd9696bee224db4 3fe62b4f07ba6ead bfdc6a32b2a6835f bfe2e003ce5619ca",
    ];

    private static readonly string[] PockeyB =
    [
        "0000000000000000 bfaa9f7a9c9ca3b3 3fea990459d3d191 3fec897f2f4fb7cc 3fd2bf855d4b1f76 bfd09df9b9a4c081 3f8c8df8a9ede954 bf222f9c6ed46200",
        "3f822effaace851e 3f9723c7655ea5a7 3fd53a78e86bbd6e bfe072a4a31ed09c 3fe7e2aba345f60c bfe4a0c0922a8a50 3fe060cbf5d3caa9 bfe299656c55a484",
        "bfd14c542b3b7a60 bfb0101cfd3f37b6 bf6db47b41a35f1d 3f56bee50c72e5b0 bf852807987a1fbf bf7151b8741a4572 bfb07c7ca165c2c5 3febf747846df646",
        "bfd3a04e26ada432 bfe2d3b927f3e20f 3fef7b7926c38196 3fd37b568b711108 bfccc41584c2d750 3fdddffbc981c5af 3f79f74ba39519c8 bf50a9357b23c868",
        "3f844f21f4ff06e4 3f9b67ef84d9f72a bfdd86c35c720c7e 3fd0908b841c83fd 3fd94f66690ac506 3fe621d89b157c60 bfdc6bd96d745c11 bfe2df8f3876a5fc",
    ];

    private static readonly string[] PockeyC =
    [
        "bfd26aa672ad8000 bfb082a65345d4ee bfd0e6f81ccce4d3 3fb5413157b77856 bfc5dec5f9d167f5 bfc4fdb4360543d5 3f945f292fc4ac3b 3f81bf62f82bf179",
        "3f7944a736ebbcd6 3f90ecaea2daaa80 3fd31dc85fe51128 bfe0712cdecbd8f6 bfd09f053fa7ebb5 bfe35dfa0cc9d370 3fcb674aca181c3c bfe24ca2a67cb5da",
        "bfa6b22826cd5fde 3fc728c9ead6f3a8 bf80fda2264d8012 bf6ac46933310e32 3f86889841df5e8d 3f8569c1b7ad8e01 bfb0b5ce3e43fd95 3feac2b73eb4db8f",
        "bfda3b046140aad8 bfe46a44ee5e8edd bfe19e98cedcc59e 3fd249f2c1901d14 3fcc7fdd3b1d2892 3fcce708e4697d45 3f911343dfba500a 3f8bf76aaba852ae",
        "3f7a62954f2b6e91 3f9b385b9f2009ec bfde558bd6890e1e 3fcebddf9d150752 3fd3fe03dccb9c05 3fc4303554cd4a01 bfc2791067a12892 bfd1829890272776",
    ];

    private static readonly string[] PockeyD =
    [
        "0000000000000000 bfa48ab6f90c3045 3feab7e0253449bc 3fedfd4c3340568d 3fd76e582c48caf1 bfd6d53db4c99e63 3f8def5ded9de6dc 3f4f2cd16f9648a8",
        "3f8245214b2bfcea 3f96e5f117fad67c 3fd54911f5dfe889 bfe07fd67de7b83f 3fe839bc21a0d0b4 bfe6cfdd525c0a35 3fe06ffcbb8f9f3a bfe5b7261ef6a5b2",
        "bfd1bc0a776871f0 bfc0ab4bfa293595 bf6dbf8e96c161d0 3f3078d92b286620 bf881395058a96bf bf7a1134d1c386a3 bfb092d13b9c47fe 3fec06abdbed65b2",
        "bfd11e029f86b08e bfe0696601f6e10f 3fef926d4768d059 3fd38cf6bd6cbd77 bfcca1c9bbacd93c 3fddd5e87f8b4d60 3f8111f848f5a7b2 3f676b5985f3145c",
        "3f82de2485ce27db 3f9b78db89efac12 bfdd9576a4f7de12 3fd09ee82a3adead 3fd72e5c2466422b 3fe93deefc9be987 bfdc6e5ae74c62e3 bfe2e28eb134cd50",
    ];

    private static readonly string[] PockeyE =
    [
        "bfdeb1c000000000 bfb37d1c76bb879f 3fc94bb14b6e5950 3feacc60d5cb1e68 3fcb6841967a8a44 bfc36dcef2bdc2c4 3f8313cad49cedac bf7ab782c321ff5e",
        "3f80df07372eee74 3f9a9df520d6e16c 3fd56ad549407596 bfe06e35f84ab1b9 3fe72f02205d4e26 bfdbfdd43b18e849 3faa727124af6eb0 bfdd829b2e304957",
        "bfd044c9e0b78a7b 3fc228310d597beb bf71252a62117c32 3f7ff8e41a18b4f5 bf69c3c883037758 3f7402397305ee8a bfafcdb30aebd5c4 3fec03e555210398",
        "bfd6f36276e1142d bfe8b64669b23ed0 3fcbdab258f03234 bfbaaf5b22be4ef8 bfcde89dc5badbbc 3fde44f5dda4685c bf62ac2e4cb48c09 bf8bcfb22b6e0376",
        "3f8e80bc4c2f3638 3f9c8cf3049a994e bfdd600e077d0190 3fd0ae4cffa43cb6 3fe4f65c41829c24 3fe26e8076fe0f40 3f9e0153f2d9d458 bfb0a16945e3dfa0",
    ];

    public static TheoryData<string, int, string, string[], string> Tolerance => new()
    {
        { "bitglitter", 48000, "0.5 0.3 0.5 0.7", BitGlitterA, "8fdd19859d15fadc" },
        { "bitglitter", 44100, "0.3 0.4 0.7 0.8", BitGlitterB, "71d1bcb71905e485" },
        { "bitglitter", 44100, "0.9 0.15 0.2 0.5", BitGlitterC, "bca7806c36f0ff2f" },
        { "pockey2", 44100, "", PockeyA, "e4a6b3cb83c71a80" },
        { "pockey2", 44100, "0.3 0.5 1", PockeyB, "b4d008beb2e5fb12" },
        { "pockey2", 48000, "0.5 0.2 0.7", PockeyC, "7e17eaa09412a015" },
        { "pockey2", 96000, "0.2 0.9 1", PockeyD, "ea718f39eb6319a5" },
        { "pockey2", 44100, "0.1 1 0.5", PockeyE, "4792534bba83fc17" },
    };

    [Theory]
    [MemberData(nameof(Tolerance))]
    public void The_model_with_a_sine_or_power_is_within_a_tolerance_of_the_plugin(string model, int rate, string knobs, string[] reference, string hash)
    {
        (double[] l, double[] r) = Run(model, rate, Knobs(model, knobs));
        Assert.Equal(hash, Hash(l, r).ToString("x16", System.Globalization.CultureInfo.InvariantCulture));
        string[] expected = [.. reference.SelectMany(row => row.Split(' '))];
        for (int k = 0; k < expected.Length / 2; k++)
        {
            int n = k * 2003;
            double a = BitConverter.Int64BitsToDouble((long)ulong.Parse(expected[2 * k], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
            double b = BitConverter.Int64BitsToDouble((long)ulong.Parse(expected[(2 * k) + 1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture));
            Assert.InRange(Math.Abs(l[n] - a), 0, 1e-14);
            Assert.InRange(Math.Abs(r[n] - b), 0, 1e-14);
        }
    }
}
