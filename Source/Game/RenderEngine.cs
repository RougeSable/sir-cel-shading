using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using VRageRender;

namespace SirCelShading
{
    // Tout ce que le greffon utilise du moteur de rendu du client
    // (VRage.Render11), résolu par réflexion une fois pour toutes. Un seul nom
    // absent, ou une forme inattendue, et Resolve rend nul avec le nom fautif :
    // l'effet s'arrête pour la session sans rien toucher.
    //
    // Noms pris dans jeu-installe/Bin64/VRage.Render11.dll décompilé.
    internal sealed class RenderEngine
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // VRageRender.MyToneMapping.Run(ISrvBindable, ISrvBindable, ISrvBindable, bool, string, bool)
        public MethodInfo Run;
        public int EnableTonemappingIndex;
        public int AlphaLuminanceIndex;

        // m_cs, m_csAlphaLuminance, m_csSkip: MyComputeShaders.Id values.
        public FieldInfo[] Fields;
        public Type IdType;

        // MyShaderCompiler.Compile(string, ShaderMacro[], MyShaderProfile, string, bool): byte[]
        // Rend nul quand le shader est refusé, sans planter.
        public MethodInfo Compile;

        // MyComputeShaders.Create(string, ShaderMacro[]): MyComputeShaders.Id
        public MethodInfo Create;

        // SharpDX.Direct3D.ShaderMacro, lu dans la signature de Compile : le
        // greffon ne se compile pas contre SharpDX, le jeu le fournit à
        // l'exécution.
        public Type MacroType;

        // MyRender11.RC.ComputeShader.SetSrv(int, ISrvBindable)
        public PropertyInfo RenderContext;
        public PropertyInfo ComputeStage;
        public MethodInfo SetSrv;

        // MyGBuffer.Main.ResolvedDepthStencil.SrvDepth
        public FieldInfo MainGBuffer;
        public PropertyInfo ResolvedDepth;
        public PropertyInfo DepthView;

        // MyGBuffer.Main.GBuffer0 (albédo) et MyGBuffer.SamplesCount : avec le
        // multi-échantillonnage, GBuffer0 n'est pas une texture simple et n'est
        // pas liée.
        public PropertyInfo Albedo;
        public PropertyInfo SamplesCount;

        public static RenderEngine Resolve(out string missing)
        {
            missing = null;
            var r = new RenderEngine();
            var render = typeof(MyShaderCompiler).Assembly;

            var toneMapping = render.GetType("VRageRender.MyToneMapping");
            if (toneMapping == null) { missing = "VRageRender.MyToneMapping"; return null; }

            r.Run = toneMapping.GetMethod("Run", Static);
            if (r.Run == null) { missing = "MyToneMapping.Run"; return null; }

            var parameters = r.Run.GetParameters();
            if (parameters.Length != 6
                || parameters[3].ParameterType != typeof(bool)
                || parameters[5].ParameterType != typeof(bool))
            {
                missing = "MyToneMapping.Run(src, avgLum, bloom, bool enableTonemapping, string, bool needsAlphaLuminance)";
                return null;
            }
            r.EnableTonemappingIndex = 3;
            r.AlphaLuminanceIndex = 5;

            r.Fields = new FieldInfo[ShaderVariants.VariantCount];
            for (var i = 0; i < r.Fields.Length; i++)
            {
                var name = ShaderVariants.GameFields[i];
                r.Fields[i] = toneMapping.GetField(name, Static);
                if (r.Fields[i] == null || r.Fields[i].IsInitOnly) { missing = "MyToneMapping." + name; return null; }
            }

            var computeShaders = render.GetType("VRageRender.MyComputeShaders");
            r.IdType = render.GetType("VRageRender.MyComputeShaders+Id");
            if (computeShaders == null || r.IdType == null) { missing = "VRageRender.MyComputeShaders.Id"; return null; }
            if (r.Fields.Any(f => f.FieldType != r.IdType)) { missing = "MyToneMapping.m_cs de type MyComputeShaders.Id"; return null; }

            // Les macros du jeu : SharpDX.Direct3D.ShaderMacro[], lu dans la
            // signature de Compile.
            foreach (var candidate in typeof(MyShaderCompiler).GetMethods(Static))
            {
                var p = candidate.GetParameters();
                if (candidate.Name == "Compile" && p.Length == 5
                    && p[0].ParameterType == typeof(string)
                    && p[1].ParameterType.IsArray
                    && p[1].ParameterType.GetElementType().Name == "ShaderMacro"
                    && p[2].ParameterType == typeof(MyShaderProfile)
                    && p[3].ParameterType == typeof(string)
                    && p[4].ParameterType == typeof(bool))
                {
                    r.Compile = candidate;
                    r.MacroType = p[1].ParameterType.GetElementType();
                }
            }
            if (r.Compile == null || r.Compile.ReturnType != typeof(byte[])) { missing = "MyShaderCompiler.Compile(string, ShaderMacro[], MyShaderProfile, string, bool)"; return null; }

            r.Create = computeShaders.GetMethod("Create", Static, null,
                new[] { typeof(string), r.MacroType.MakeArrayType() }, null);
            if (r.Create == null || r.Create.ReturnType != r.IdType) { missing = "MyComputeShaders.Create(string, ShaderMacro[])"; return null; }

            var render11 = render.GetType("VRageRender.MyRender11");
            r.RenderContext = render11 == null ? null : render11.GetProperty("RC", Static);
            if (r.RenderContext == null) { missing = "MyRender11.RC"; return null; }

            r.ComputeStage = r.RenderContext.PropertyType.GetProperty("ComputeShader", Instance);
            if (r.ComputeStage == null) { missing = "MyRenderContext.ComputeShader"; return null; }

            var resource = render.GetType("VRage.Render11.Resources.ISrvBindable");
            if (resource == null) { missing = "VRage.Render11.Resources.ISrvBindable"; return null; }

            r.SetSrv = r.ComputeStage.PropertyType.GetMethod("SetSrv", Instance, null,
                new[] { typeof(int), resource }, null);
            if (r.SetSrv == null) { missing = "MyCommonStage.SetSrv(int, ISrvBindable)"; return null; }

            var gbuffer = render.GetType("VRage.Render11.Resources.MyGBuffer");
            r.MainGBuffer = gbuffer == null ? null : gbuffer.GetField("Main", Static);
            if (r.MainGBuffer == null) { missing = "MyGBuffer.Main"; return null; }

            r.ResolvedDepth = gbuffer.GetProperty("ResolvedDepthStencil", Instance);
            if (r.ResolvedDepth == null) { missing = "MyGBuffer.ResolvedDepthStencil"; return null; }

            // La propriété est déclarée sur l'interface IDepthStencil.
            r.DepthView = r.ResolvedDepth.PropertyType.GetProperty("SrvDepth", Instance);
            if (r.DepthView == null || !resource.IsAssignableFrom(r.DepthView.PropertyType))
            {
                missing = "IDepthStencil.SrvDepth";
                return null;
            }

            // IRtvTexture, qui étend ISrvBindable.
            r.Albedo = gbuffer.GetProperty("GBuffer0", Instance);
            if (r.Albedo == null || !resource.IsAssignableFrom(r.Albedo.PropertyType))
            {
                missing = "MyGBuffer.GBuffer0";
                return null;
            }

            r.SamplesCount = gbuffer.GetProperty("SamplesCount", Instance);
            if (r.SamplesCount == null || r.SamplesCount.PropertyType != typeof(int))
            {
                missing = "MyGBuffer.SamplesCount";
                return null;
            }

            return r;
        }

        // Les macros au format du jeu (SharpDX.Direct3D.ShaderMacro[]).
        public Array ToGameMacros(IList<MacroDefinition> macros)
        {
            var result = Array.CreateInstance(MacroType, macros.Count);
            for (var i = 0; i < macros.Count; i++)
                result.SetValue(Activator.CreateInstance(MacroType, macros[i].Name, macros[i].Value), i);
            return result;
        }

        // La profondeur de la scène, ou nul tant que le GBuffer n'est pas prêt.
        public object Depth()
        {
            var main = MainGBuffer.GetValue(null);
            if (main == null)
                return null;
            var depth = ResolvedDepth.GetValue(main, null);
            if (depth == null)
                return null;
            return DepthView.GetValue(depth, null);
        }

        // L'albédo de la scène, ou nul tant que le GBuffer n'est pas prêt ou quand
        // il est multi-échantillonné : le shader garde alors l'éclairage du jeu.
        public object AlbedoTexture()
        {
            var main = MainGBuffer.GetValue(null);
            if (main == null)
                return null;
            if ((int)SamplesCount.GetValue(main, null) > 1)
                return null;
            return Albedo.GetValue(main, null);
        }

        public object ComputeShaderStage()
        {
            var context = RenderContext.GetValue(null, null);
            return context == null ? null : ComputeStage.GetValue(context, null);
        }
    }
}
