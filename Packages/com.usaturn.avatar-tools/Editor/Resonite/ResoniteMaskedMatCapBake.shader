Shader "Hidden/Usaturn/MaskedAdditiveMatCap"
{
    Properties
    {
        _MainTex ("Baked base", 2D) = "white" {}
        _Mask1 ("First MatCap mask", 2D) = "white" {}
        _Mask2 ("Second MatCap mask", 2D) = "white" {}
        _MatCapHighlight1 ("First MatCap highlight", Vector) = (0,0,0,0)
        _MatCapHighlight2 ("Second MatCap highlight", Vector) = (0,0,0,0)
        [HDR] _Tint1 ("First MatCap tint", Color) = (1,1,1,1)
        [HDR] _Tint2 ("Second MatCap tint", Color) = (1,1,1,1)
        _ReflectionMask ("Reflection color mask", 2D) = "white" {}
        _MetallicMask ("Metallic mask", 2D) = "white" {}
        _Metallic ("Baked metallic", Float) = 0
        _Reflectance ("Baked reflectance", Float) = 0
        _CubeHighlight ("Cubemap highlight", Vector) = (0,0,0,0)
        [HDR] _CubeTint ("Cubemap tint", Color) = (1,1,1,1)
        [HDR] _ReflectionTint ("Reflection tint", Color) = (1,1,1,1)
        _ReflectionCubeTex ("Reflection cubemap", Cube) = "black" {}
        _CubeMip ("Cubemap mip level", Float) = 0
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex, _Mask1, _Mask2, _ReflectionMask, _MetallicMask;
            float4 _Mask1_ST, _Mask2_ST, _ReflectionMask_ST, _MetallicMask_ST;
            float4 _Tint1, _Tint2;
            float4 _MatCapHighlight1, _MatCapHighlight2;
            float _Metallic, _Reflectance;
            float4 _CubeHighlight, _CubeTint, _ReflectionTint;

            float4 frag(v2f_img input) : SV_Target
            {
                float4 color = tex2D(_MainTex, input.uv);
                float basePeak = max(color.r, max(color.g, color.b));
                float metal = saturate(_Metallic * tex2D(_MetallicMask, TRANSFORM_TEX(input.uv, _MetallicMask)).r);
                float3 specular = lerp(_Reflectance.xxx, color.rgb, metal);
                float4 reflectionMask = tex2D(_ReflectionMask, TRANSFORM_TEX(input.uv, _ReflectionMask)) * _ReflectionTint;
                // Schlick's Fresnel at a fixed oblique angle (N dot V = 0.25).
                float3 fresnel = lerp(specular, 1.0, 0.2373046875);
                color.rgb = color.rgb * (1.0 - metal) +
                    _CubeHighlight.rgb * _CubeTint.rgb * reflectionMask.rgb * reflectionMask.a * fresnel;
                color.rgb += tex2D(_Mask1, TRANSFORM_TEX(input.uv, _Mask1)).rgb *
                    _MatCapHighlight1.rgb * _Tint1.rgb * _Tint1.a;
                color.rgb += tex2D(_Mask2, TRANSFORM_TEX(input.uv, _Mask2)).rgb *
                    _MatCapHighlight2.rgb * _Tint2.rgb * _Tint2.a;
                // Leave the base brightness alone and roll off added highlights before clipping.
                float knee = clamp(basePeak, 0.72, 1.0);
                float peak = max(color.r, max(color.g, color.b));
                float excess = max(0.0, peak - knee);
                float headroom = 1.0 - knee;
                float rolledPeak = knee + headroom * excess / max(0.0001, headroom + excess);
                color.rgb *= min(1.0, rolledPeak / max(peak, 0.0001));
                return color;
            }
            ENDCG
        }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            samplerCUBE _ReflectionCubeTex;
            float4 _ReflectionCubeTex_HDR;
            float _CubeMip;

            float4 frag(v2f_img input) : SV_Target
            {
                // Uniform steps in height and longitude sample equal areas on the sphere.
                float height = 2.0 * input.uv.y - 1.0;
                float longitude = 2.0 * UNITY_PI * input.uv.x;
                float radius = sqrt(saturate(1.0 - height * height));
                float3 direction = float3(radius * cos(longitude), height, radius * sin(longitude));
                float4 texel = texCUBElod(_ReflectionCubeTex, float4(direction, _CubeMip));
                float3 color = _ReflectionCubeTex_HDR.x > 0 ? DecodeHDR(texel, _ReflectionCubeTex_HDR) : texel.rgb;
                return float4(color, 1.0);
            }
            ENDCG
        }
    }
}
