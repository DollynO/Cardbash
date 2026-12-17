shader_type canvas_item;
render_mode unshaded;

uniform vec2 safe_center;
uniform float safe_radius;
varying vec2 world_position;

void vertex() {
	world_position = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy;
}

void fragment() {
	float outside = distance(world_position, safe_center) - safe_radius;
	float diagonal = fract((world_position.x + world_position.y) / 48.0);
	float stripe = smoothstep(0.05, 0.14, diagonal) * (1.0 - smoothstep(0.32, 0.43, diagonal));
	float rim = 1.0 - smoothstep(0.0, 48.0, outside);
	float opacity = step(0.001, outside) * (0.16 + 0.08 * stripe + 0.20 * rim);
	COLOR = vec4(0.88, 0.14, 0.09, opacity);
}
