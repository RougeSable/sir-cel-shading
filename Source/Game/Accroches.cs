using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace SirCelShading
{
    // Les accroches du greffon sur le jeu, posées et retirées par ce seul fichier :
    // le greffon les pose au chargement, et le banc des crochets (tests) les pose
    // de la même façon contre les bibliothèques du jeu installé, sans lancer le jeu.
    //
    // Une seule méthode du jeu est accrochée : MyToneMapping.Run, la passe des
    // couleurs finales (préfixe, postfixe et finaliseur de FinalColorsPass).
    public static class Accroches
    {
        // Le nom d'une méthode du jeu, comme dans le relevé greffes.txt de Sir
        // Correctifs Torch : « Espace.Type.Méthode(Type1, Type2) ».
        public static string NomDeLaMethode(MethodBase methode)
        {
            var type = methode.DeclaringType;
            var parametres = new List<string>();
            foreach (var parametre in methode.GetParameters())
                parametres.Add(parametre.ParameterType.Name);
            return (type == null ? string.Empty : (type.FullName ?? type.Name) + ".")
                + methode.Name + "(" + string.Join(", ", parametres.ToArray()) + ")";
        }

        // Pose les accroches du greffon sur la méthode du jeu donnée. Une accroche
        // refusée lève une exception dont le message nomme la méthode.
        internal static void Poser(Harmony harmony, MethodBase methode)
        {
            Poser(harmony, methode, typeof(FinalColorsPass));
        }

        // Le type donné porte les méthodes Prefix, Postfix et Finalizer.
        internal static void Poser(Harmony harmony, MethodBase methode, Type passe)
        {
            if (methode == null)
                throw new MissingMethodException("accroche impossible : méthode du jeu introuvable");

            try
            {
                harmony.Patch(methode,
                    prefix: new HarmonyMethod(passe.GetMethod("Prefix")),
                    postfix: new HarmonyMethod(passe.GetMethod("Postfix")),
                    finalizer: new HarmonyMethod(passe.GetMethod("Finalizer")));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(
                    "accroche refusée sur " + NomDeLaMethode(methode) + " : " + e.Message, e);
            }
        }

        // Retire les accroches du greffon, seulement les siennes, jamais celles d'un autre.
        internal static void Retirer(Harmony harmony)
        {
            harmony.UnpatchAll(SirCelShadingPlugin.Id);
        }
    }
}
