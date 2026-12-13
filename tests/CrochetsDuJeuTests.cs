using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Xunit;
using Xunit.Sdk;

namespace SirCelShading.Tests
{
    /// <summary>
    /// Chaque accroche du greffon se pose sur le jeu installé (voir
    /// <see cref="BancDesCrochets"/>) : une mise à jour du jeu qui la casse fait échouer
    /// ces tests, au lieu de couper l'effet chez le joueur.
    /// </summary>
    // Le banc pose les accroches sous l'identité du greffon : ces tests passent seuls.
    [Collection(CrochetsSeuls.Nom)]
    public sealed class CrochetsDuJeuTests
    {
        // La seule méthode du jeu que le greffon accroche : la passe des couleurs finales.
        private const string CouleursFinales =
            "VRageRender.MyToneMapping.Run(ISrvBindable, ISrvBindable, ISrvBindable, Boolean, String, Boolean)";

        static CrochetsDuJeuTests()
        {
            BancDesCrochets.BrancherLeJeu();
        }

        [Fact]
        public void LesAccrochesSePosentContreLeJeuInstalle()
        {
            BancDesCrochets.Verifier(BancDesCrochets.PoserSurLeJeu, new[] { CouleursFinales });
        }

        [Fact]
        public void LaListeDesMethodesAccrocheesEstExacte()
        {
            var posees = BancDesCrochets.Verifier(BancDesCrochets.PoserSurLeJeu, new[] { CouleursFinales });

            Assert.Equal(new[] { CouleursFinales }, posees.ToArray());
        }

        [Fact]
        public void UneAccrocheQuiNeSePosePasNommeSaMethode()
        {
            // Méthode introuvable.
            var introuvable = Assert.Throws<XunitException>(() => BancDesCrochets.Verifier(
                harmony => Accroches.Poser(harmony, BancDesCrochets.Trouver(typeof(CibleDuBanc), "Disparue"), typeof(PasseDuBanc)),
                new string[0]));
            Assert.Contains("CibleDuBanc.Disparue", introuvable.Message);

            // Paramètres changés.
            var changee = Assert.Throws<XunitException>(() => BancDesCrochets.Verifier(
                harmony => Accroches.Poser(harmony, BancDesCrochets.Trouver(typeof(CibleDuBanc), "Fonction", typeof(string)), typeof(PasseDuBanc)),
                new string[0]));
            Assert.Contains("CibleDuBanc.Fonction(String)", changee.Message);

            // Accroche refusée : le préfixe réclame un paramètre que la méthode n'a pas.
            var refusee = Assert.Throws<XunitException>(() => BancDesCrochets.Verifier(
                harmony => Accroches.Poser(harmony, BancDesCrochets.Trouver(typeof(CibleDuBanc), "Fonction", typeof(int)), typeof(PasseRefuseeDuBanc)),
                new string[0]));
            Assert.Contains("CibleDuBanc.Fonction(Int32)", refusee.Message);

            // Le banc ne laisse rien derrière lui, même quand il échoue.
            Assert.Empty(BancDesCrochets.Accrochees());
        }

        [Fact]
        public void LeReleveEcritUneLigneParMethodeTrieeSansDoublon()
        {
            var fichier = Path.Combine(Path.GetTempPath(), "sir-cel-shading-releve-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                BancDesCrochets.Verifier(BancDesCrochets.PoserSurLeJeu, new[] { CouleursFinales }, fichier);

                var lignes = File.ReadAllLines(fichier);
                Assert.Equal(new[] { "Sir Cel Shading;" + CouleursFinales }, lignes);
                Assert.Equal(lignes.OrderBy(l => l, StringComparer.Ordinal).ToArray(), lignes);
                Assert.Equal(lignes.Length, lignes.Distinct().Count());
                // Écrit en UTF-8, sans marque d'ordre des octets.
                var octets = File.ReadAllBytes(fichier);
                Assert.False(octets.Length >= 3 && octets[0] == 0xEF && octets[1] == 0xBB && octets[2] == 0xBF);

                // Triées, sans doublon, quel que soit l'ordre et le nombre des accroches.
                var texte = BancDesCrochets.Releve(new[] { "Z.B()", "A.C(Int32)", "Z.B()", "A.A()" });
                Assert.Equal("Sir Cel Shading;A.A()\r\nSir Cel Shading;A.C(Int32)\r\nSir Cel Shading;Z.B()\r\n", texte);
            }
            finally
            {
                if (File.Exists(fichier))
                    File.Delete(fichier);
            }
        }

        [Fact]
        public void LesAccrochesSontRetireesALaFin()
        {
            BancDesCrochets.Verifier(BancDesCrochets.PoserSurLeJeu, new[] { CouleursFinales });

            Assert.Empty(BancDesCrochets.Accrochees());
            Assert.DoesNotContain(
                Harmony.GetAllPatchedMethods().ToList(),
                methode => Harmony.GetPatchInfo(methode).Owners.Contains(SirCelShadingPlugin.Id));
        }
    }

    // Une méthode et des accroches qui n'appartiennent qu'au banc : elles font échouer la pose.
    internal static class CibleDuBanc
    {
        public static void Fonction(int valeur)
        {
        }
    }

    internal static class PasseDuBanc
    {
        public static void Prefix()
        {
        }

        public static void Postfix()
        {
        }

        public static Exception Finalizer(Exception __exception)
        {
            return __exception;
        }
    }

    internal static class PasseRefuseeDuBanc
    {
        // Aucun paramètre de ce nom dans la méthode accrochée : Harmony refuse.
        public static void Prefix(int parametreInexistant)
        {
        }

        public static void Postfix()
        {
        }

        public static Exception Finalizer(Exception __exception)
        {
            return __exception;
        }
    }

    [CollectionDefinition(Nom, DisableParallelization = true)]
    public sealed class CrochetsSeuls
    {
        public const string Nom = "Crochets du jeu, seuls";
    }
}
