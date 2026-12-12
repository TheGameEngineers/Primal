// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
#pragma once
#include "D3D12CommonHeaders.h"

namespace primal::graphics::d3d12::content {

bool initialize();
void shutdown();
void process_resource_swaps(u32 frame_idx, bool force_swap = false);

namespace submesh {

struct views_cache
{
    D3D12_GPU_VIRTUAL_ADDRESS *const    position_buffers;
    D3D12_GPU_VIRTUAL_ADDRESS *const    element_buffers;
    D3D12_INDEX_BUFFER_VIEW *const      index_buffer_views;
    D3D_PRIMITIVE_TOPOLOGY *const       primitive_topologies;
    u32 *const                          elements_types;
};

void add(const u8 *const data, id::id_type *const ids, u32 count);
void remove(const id::id_type *const ids, u32 count);
bool swap(const u8 *const data, const id::id_type *const ids, u32 count);
void get_views(const id::id_type *const gpu_ids, u32 id_count, const views_cache& cache);
} // namespace submesh

namespace texture {
id::id_type add(const u8* const data);
void remove(id::id_type id);
bool swap(id::id_type id, const u8* const data);
void get_descriptor_indices(const id::id_type *const texture_ids, u32 id_count, u32 *const indices);
} // namespace texture

namespace material {

struct materials_cache
{
    ID3D12RootSignature* *const     root_signatures;
    ID3D12CommandSignature* *const   cmd_signatures;
    material_type::type *const      material_types;
    u32* *const                     descriptor_indices;
    u32 *const                      texture_count;
    material_surface* *const        material_surfaces;
};

id::id_type add(material_init_info info);
void remove(id::id_type id);
void get_materials(const id::id_type *const material_ids, u32 material_count, const materials_cache& cache, u32& descriptor_index_count);
} // namespace material

namespace render_item {

struct items_cache
{
    id::id_type *const          entity_ids;
    id::id_type *const          submesh_gpu_ids;
    id::id_type *const          material_ids;
    ID3D12PipelineState* *const gpass_psos;
    ID3D12PipelineState* *const depth_psos;
};

id::id_type add(id::id_type entity_id, id::id_type geometry_content_id, u32 material_count, const id::id_type *const material_ids);
void remove(id::id_type id);
void get_d3d12_render_item_ids(const frame_info& info, utl::vector<id::id_type>& d3d12_render_item_ids);
void get_items(const id::id_type *const d3d12_render_item_ids, u32 id_count, const items_cache& cache);
} // namespace render_item
}