using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Xunit;
using Xunit.Sdk;

namespace SirCelShading.Tests
{
    /// <summary>
    /// Les accroches du greffon posées comme il les pose au chargement dans le jeu
    /// (Accroches.Poser, sur la méthode que RenderEngine.Resolve trouve), contre les
    /// bibliothèques du jeu installé : le dossier de la variable SE_BIN64, sinon
    /// jeu-installe/Bin64 à la racine du bac. Le jeu n'est pas lancé.
    /// </summary>
    /// <remarks>
    /// Une mise à jour du jeu qui renomme une méthode ou change ses paramètres ne casse
    /// rien à la compilation : l'accroche tombe au chargement, chez le joueur. Ici, le
    /// banc échoue le jour même, avec le nom de la méthode. Même rôle que
    /// BancDesCrochets des greffons Torch du studio, ici les accroches passent par Harmony.
    /// </remarks>
    internal static class BancDesCrochets
    {
        /// <summary>La variable qui donne le fichier du relevé des méthodes accrochées.</summary>
        internal const string VariableDuReleve = "SIR_ACCROCHES_RELEVEES";

        private static readonly object Verrou = new object();

        /// <summary>Le dossier Bin64 du jeu installé, nul s'il manque.</summary>
        internal static readonly string DossierDuJeu = TrouverLeJeu();

        static BancDesCrochets()
        {
            if (DossierDuJeu == null)
                return;
            AppDomain.CurrentDomain.AssemblyResolve += (expediteur, demande) =>
            {
                var chemin = Path.Combine(DossierDuJeu, new AssemblyName(demande.Name).Name + ".dll");
                return File.Exists(chemin) ? Assembly.LoadFrom(chemin) : null;
            };
        }

        /// <summary>
        /// À appeler depuis le constructeur statique de la classe de tests : le banc sait
        /// alors où lire les bibliothèques du jeu avant que le greffon en demande une.
        /// </summary>
        internal static void BrancherLeJeu()
        {
        }

        private static string TrouverLeJeu()
        {
            var donne = Environment.GetEnvironmentVariable("SE_BIN64");
            if (!string.IsNullOrWhiteSpace(donne) && File.Exists(Path.Combine(donne, "Sandbox.Game.dll")))
                return donne;

            var dossier = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dossier != null)
            {
                var jeu = Path.Combine(dossier.FullName, "jeu-installe", "Bin64");
                if (File.Exists(Path.Combine(jeu, "Sandbox.Game.dll")))
                    return jeu;
                dossier = dossier.Parent;
            }
            return null;
        }

        /// <summary>
        /// Pose les accroches du greffon comme au chargement dans le jeu : celles du jeu
        /// installé, sur la méthode qu'il trouve, avec les mêmes fonctions.
        /// </summary>
        internal static void PoserSurLeJeu(Harmony harmony)
        {
            if (DossierDuJeu == null)
                throw new InvalidOperationException(
                    "jeu installé introuvable : la variable SE_BIN64 doit donner le dossier Bin64 du jeu, sans quoi rien ne serait vérifié (cherché aussi dans jeu-installe/Bin64 remonté depuis "
                    + AppDomain.CurrentDomain.BaseDirectory + ").");

            string manque;
            var moteur = RenderEngine.Resolve(out manque);
            if (moteur == null)
                throw new MissingMethodException("VRageRender.MyToneMapping.Run : introuvable ou changée dans le jeu installé (" + manque + ")");

            Accroches.Poser(harmony, moteur.Run);
        }

        /// <summary>
        /// Pose les accroches par <paramref name="poser"/> sur un Harmony neuf, exige que
        /// les méthodes accrochées soient exactement <paramref name="attendues"/> (au format
        /// de Accroches.NomDeLaMethode), écrit le relevé s'il est demandé, puis retire tout.
        /// Une accroche qui ne se pose pas fait échouer le banc avec le nom de sa méthode.
        /// </summary>
        /// <param name="fichierDuReleve">Le fichier du relevé ; sinon celui de SIR_ACCROCHES_RELEVEES, s'il est posée.</param>
        internal static IList<string> Verifier(Action<Harmony> poser, string[] attendues, string fichierDuReleve = null)
        {
            lock (Verrou)
            {
                var harmony = new Harmony(SirCelShadingPlugin.Id);
                try
                {
                    try
                    {
                        poser(harmony);
                    }
                    catch (Exception erreur)
                    {
                        throw new XunitException("Une accroche du greffon ne se pose pas : " + Message(erreur));
                    }

                    var posees = Accrochees();
                    var voulues = attendues.OrderBy(n => n, StringComparer.Ordinal).ToList();
                    Assert.True(voulues.SequenceEqual(posees),
                        "Méthodes du jeu accrochées attendues :\n" + string.Join("\n", voulues)
                        + "\nMéthodes accrochées :\n" + string.Join("\n", posees));

                    var fichier = fichierDuReleve ?? Environment.GetEnvironmentVariable(VariableDuReleve);
                    if (!string.IsNullOrWhiteSpace(fichier))
                        EcrireLeReleve(fichier, posees);
                    return posees;
                }
                finally
                {
                    Accroches.Retirer(harmony);
                }
            }
        }

        /// <summary>
        /// Les méthodes du jeu que le greffon accroche en ce moment, par leur nom au
        /// format du relevé, triées (ordre des caractères), sans doublon.
        /// </summary>
        internal static IList<string> Accrochees()
        {
            var noms = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var methode in Harmony.GetAllPatchedMethods().ToList())
            {
                var info = Harmony.GetPatchInfo(methode);
                if (info != null && info.Owners.Contains(SirCelShadingPlugin.Id))
                    noms.Add(Accroches.NomDeLaMethode(methode));
            }
            return noms.ToList();
        }

        /// <summary>
        /// Le relevé, au format de greffes.txt de Sir Correctifs Torch : une ligne
        /// « nom du greffon;méthode du jeu » par méthode, triées, sans doublon.
        /// </summary>
        internal static string Releve(IEnumerable<string> methodes)
        {
            var lignes = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var methode in methodes)
                lignes.Add(Propre(Texts.DisplayName) + ";" + Propre(methode));

            var texte = new StringBuilder();
            foreach (var ligne in lignes)
                texte.Append(ligne).Append("\r\n");
            return texte.ToString();
        }

        private static void EcrireLeReleve(string fichier, IEnumerable<string> methodes)
        {
            var dossier = Path.GetDirectoryName(Path.GetFullPath(fichier));
            if (!string.IsNullOrEmpty(dossier))
                Directory.CreateDirectory(dossier);
            File.WriteAllText(fichier, Releve(methodes), new UTF8Encoding(false));
        }

        // Un nom tient sur sa ligne et ne coupe pas la ligne en deux.
        private static string Propre(string texte)
        {
            return texte.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        /// <summary>La méthode d'un type, ou une erreur qui la nomme : introuvable, ou aux paramètres changés.</summary>
        internal static MethodBase Trouver(Type type, string nom, params Type[] parametres)
        {
            var methode = type.GetMethod(nom,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, parametres, null);
            if (methode == null)
                throw new MissingMethodException(type.FullName + "." + nom + "(" + string.Join(", ", parametres.Select(p => p.Name)) + ") : méthode introuvable ou paramètres changés");
            return methode;
        }

        private static string Message(Exception erreur)
        {
            var messages = new List<string>();
            for (var e = erreur; e != null; e = e.InnerException)
                messages.Add(e.Message);
            return string.Join(" / ", messages);
        }
    }
}
