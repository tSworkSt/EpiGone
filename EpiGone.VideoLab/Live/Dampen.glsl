//!HOOK MAIN
//!BIND HOOKED
//!DESC EpiGone live SDR damping

vec4 hook()
{
    vec3 rgb = HOOKED_tex(HOOKED_pos).rgb;
    float luma = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
    vec3 color = rgb - vec3(luma);
    // LiveCapture supplies the two integer percentages before compiling the shader.
    float brightness = float(BRIGHTNESS_PERCENT) / 100.0;
    float chroma = float(COLOR_PERCENT) / 100.0;
    return vec4(brightness * vec3(luma) + chroma * color, 1.0);
}
