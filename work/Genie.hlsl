cbuffer Frame : register(b0) {
    float4 source; // left, top, right, bottom in overlay pixels
    float2 dock;
    float phase;
    float padding;
};
Texture2D picture : register(t0);
SamplerState filtered : register(s0);

float4 vertex(uint id : SV_VertexID) : SV_Position {
    float2 corner = float2((id << 1) & 2, id & 2);
    return float4(corner * float2(2,-2) + float2(-1,1), 0, 1);
}

float4 pixel(float4 pos : SV_Position) : SV_Target {
    float travel = smoothstep(0.09, 1.0, phase);
    float tail = smoothstep(0, 0.82, phase);
    float top = lerp(source.y, dock.y - 1, travel);
    float bottom = lerp(source.w, dock.y + 1, tail);
    float v = (pos.y - top) / max(1.0, bottom - top);
    float row = saturate(v);
    float bend = smoothstep(0, 1, (phase - .29 * (1-row)) / (.92-.29*(1-row)));
    float left = lerp(source.x, dock.x - 3, bend);
    float right = lerp(source.z, dock.x + 3, bend);
    float2 uv = float2((pos.x-left)/max(1, right-left), v);
    float2 dx=ddx(uv), dy=ddy(uv);
    float2 edge = min(uv, 1-uv) / max(abs(dx)+abs(dy), 0.000001);
    float coverage = saturate(min(edge.x, edge.y) + .5);
    clip(min(edge.x,edge.y)+.5);
    // Mip levels are filtered in linear light. Return sRGB to the desktop compositor.
    float3 linearColor = picture.SampleGrad(filtered, saturate(uv), dx, dy).rgb;
    float3 srgb = max(1.055*pow(max(linearColor,0.0031308),1.0/2.4)-0.055,0);
    srgb = lerp(linearColor*12.92, srgb, step(0.0031308,linearColor));
    // Stable sub-LSB dither for the final 8-bit quantization during compression.
    float noise = frac(52.9829189 * frac(dot(floor(pos.xy),float2(.06711056,.00583715))))-.5;
    srgb = saturate(srgb + noise / 255 * smoothstep(0,.20,phase));
    coverage *= 1-smoothstep(.94,1,phase);
    return float4(srgb * coverage, coverage);
}
