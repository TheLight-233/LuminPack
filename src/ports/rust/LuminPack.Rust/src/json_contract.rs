//! Projects models through a public DTO using Serde and UTF-8 JSON.

use serde::{Deserialize, Serialize};

/// Writes the public DTO returned by the mapping as UTF-8 JSON bytes.
pub fn serialize<'a, Model, Contract>(
    model: &'a Model,
    to_contract: impl FnOnce(&'a Model) -> serde_json::Result<Contract>,
) -> serde_json::Result<Vec<u8>>
where
    Model: ?Sized,
    Contract: Serialize,
{
    serde_json::to_vec(&to_contract(model)?)
}

/// Reads a complete UTF-8 JSON document before invoking the DTO mapping.
pub fn deserialize<'a, Model, Contract>(
    input: &'a [u8],
    from_contract: impl FnOnce(Contract) -> serde_json::Result<Model>,
) -> serde_json::Result<Model>
where
    Contract: Deserialize<'a>,
{
    from_contract(serde_json::from_slice(input)?)
}
