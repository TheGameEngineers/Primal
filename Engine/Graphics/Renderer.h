// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
#pragma once
#include "CommonHeaders.h"
#include "Platform/Window.h"
#include "EngineAPI/Camera.h"
#include "EngineAPI/Light.h"

namespace primal::graphics {

struct renderer_option {
    enum option :u64 {
        vsync,
        raytracing,
        msaa,

        count
    };
};

struct frame_info
{
    id::id_type*    render_item_ids{ nullptr };
    f32*            thresholds{ nullptr };
    u64             light_set_key{ 0 };
    f32             last_frame_time{ 16.7f };
    f32             average_frame_time{ 16.7f };
    u32             render_item_count{ 0 };
    camera_id       camera_id{ id::invalid_id };
};

DEFINE_TYPED_ID(surface_id);

class surface
{
public:
    constexpr explicit surface(surface_id id) : _id{ id } {}
    constexpr surface() = default;
    constexpr surface_id get_id() const { return _id; }
    constexpr bool is_valid() const { return id::is_valid(_id); }

    void resize(u32 width, u32 height) const;
    u32 width() const;
    u32 height() const;
    void render(frame_info info) const;
private:
    surface_id _id{ id::invalid_id };
};

struct render_surface
{
    platform::window            window{};
    primal::graphics::surface   surface{};
};

struct directional_light_params {};

struct point_light_params
{
    math::v3    attenuation;
    f32         range;
};

struct spot_light_params
{
    math::v3    attenuation;
    f32         range;
    // Umbra angle in radians [0, pi)
    f32         umbra;
    // Penumbra angle in radians [umbra, pi)
    f32         penumbra;
};

struct ambient_params
{
    id::id_type diffuse_texture_id{ id::invalid_id };
    id::id_type specular_texture_id{ id::invalid_id };
    id::id_type brdf_lut_texture_id{ id::invalid_id };
};

struct light_init_info
{
    u64                             light_set_key{ 0 };
    id::id_type                     entity_id{ id::invalid_id };
    light::type                     type{};
    f32                             intensity{ 1.f };
    math::v3                        color{ 1.f, 1.f, 1.f };
    union
    {
        directional_light_params    directional_params;
        point_light_params          point_params;
        spot_light_params           spot_params;
        ambient_params              ambient_params;
    };
    bool                            is_enabled{ true };
};

struct light_parameter {
    enum parameter : u32 {
        is_enabled,
        intensity,
        color,
        attenuation,
        range,
        umbra,
        penumbra,
        type,
        entity_id,

        count
    };
};

struct camera_parameter {
    enum parameter : u32 {
        up_vector,
        field_of_view,
        aspect_ratio,
        orthographic_size,
        near_z,
        far_z,
        view,
        projection,
        inverse_projection,
        view_projection,
        inverse_view_projection,
        type,
        entity_id,

        count
    };
};

struct camera_init_info
{
    id::id_type     entity_id{ id::invalid_id };
    camera::type    type{};
    math::v3        up;
    union {
        f32         field_of_view;
        f32         orthographic_size;
    };
    f32             aspect_ratio;
    f32             near_z;
    f32             far_z;
};

struct perspective_camera_init_info : public camera_init_info
{
    explicit perspective_camera_init_info(id::id_type id)
    {
        assert(id::is_valid(id));
        entity_id = id;
        type = camera::perspective;
        up = { 0.f, 1.f, 0.f };
        field_of_view = 0.25f;
        aspect_ratio = 16.f / 10.f;
        near_z = 0.1f;
        far_z = 100.f;
    }
};

struct orthographic_camera_init_info : public camera_init_info
{
    explicit orthographic_camera_init_info(id::id_type id)
    {
        assert(id::is_valid(id));
        entity_id = id;
        type = camera::orthographic;
        up = { 0.f, 1.f, 0.f };
        orthographic_size = 4.f;
        aspect_ratio = 16.f / 10.f;
        near_z = 0.01f;
        far_z = 100.f;
    }
};

struct shader_flags {
    enum flags : u32 {
        none = 0x0,
        vertex = 0x01,
        hull = 0x02,
        domain = 0x04,
        geometry = 0x08,
        pixel = 0x10,
        compute = 0x20,
        amplification = 0x40,
        mesh = 0x80,
    };
};

struct shader_type {
    enum type : u32 {
        vertex = 0,
        hull,
        domain,
        geometry,
        pixel,
        compute,
        amplification,
        mesh,

        count
    };
};

struct material_type {
    enum type : u32 {
        opaque,
        // transparent, unlit, clear_coat, cloth, skin, foliage, hair, etc.

        count
    };
};

struct material_surface
{
    u8  base_color[4]{ 255, 255, 255, 255 };
    u8  emissive[3]{ 0, 0, 0 };
    u8  metallic{ 0 };
    u8  roughness{ 225 };
    u8  input_mask{ 0 }; // A set bit means to use a texture for the corresponding surface property
    u16 emissive_intensity{ 0 };
};

struct material_init_info
{
    id::id_type*        texture_ids;
    material_surface    surface;
    material_type::type type;
    u32                 texture_count; // NOTE: textures are optional, so, texture count may be 0 and texture_ids may be nullptr.
    id::id_type         shader_ids[shader_type::count]{ id::invalid_id, id::invalid_id, id::invalid_id, id::invalid_id, id::invalid_id, id::invalid_id, id::invalid_id, id::invalid_id };
};

struct primitive_topology {
    enum type : u32 {
        point_list = 1,
        line_list,
        line_strip,
        triangle_list,
        triangle_strip,

        count
    };
};

enum class graphics_platform :u32
{
    direct3d12 = 0,
};

bool initialize(graphics_platform platform);
void shutdown();

void set_option(renderer_option::option option, const void *const parameter, u32 parameter_size);
void get_option(renderer_option::option option, void *const parameter, u32 parameter_size);

// Get the location of compiled engine shaders relative to the executable's path.
// The path is for the graphics API that's currently in use.
const char* get_engine_shaders_path();

// Get the location of compiled engine shaders, for the specified platform, relative to the executable's path.
// The path is for the graphics API that's currently in use.
const char* get_engine_shaders_path(graphics_platform platform);

surface create_surface(platform::window window);
void remove_surface(surface_id id);

void create_light_set(u64 light_set_key);
void remove_light_set(u64 light_set_key);

light create_light(light_init_info info);
void remove_light(light_id id, u64 light_set_key);
light get_light(id::id_type entity_id);
void update_lights();

camera create_camera(camera_init_info info);
void remove_camera(camera_id id);
camera get_camera(id::id_type entity_id);
void update_cameras();

void add_mesh(const u8 *const data, id::id_type *const ids, u32 count);
void remove_mesh(const id::id_type *const ids, u32 count);
bool swap_mesh(const u8 *const data, const id::id_type *const ids, u32 count);

id::id_type add_texture(const u8 *const data);
void remove_texture(id::id_type id);
bool swap_texture(id::id_type id, const u8 *const data);

id::id_type add_material(material_init_info info);
void remove_material(id::id_type id);

id::id_type add_render_item(id::id_type entity_id, id::id_type geometry_content_id,
    u32 material_count, const id::id_type *const material_ids);
void remove_render_item(id::id_type id);
}