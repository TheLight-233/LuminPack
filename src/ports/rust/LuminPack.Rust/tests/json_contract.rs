#![cfg(feature = "values")]

use luminpack::json_contract::{deserialize, serialize};
use serde::de::Error;
use serde_json::{json, Value};

const FIXTURE: &[u8] =
    include_bytes!("../../../../../tests/LuminPack.Tests.JsonAdapters/Fixtures/public-envelope.json");

#[derive(Debug, PartialEq)]
struct Envelope {
    scores: Vec<Option<u32>>,
    tail: u32,
}

fn from_contract(contract: Value) -> serde_json::Result<Envelope> {
    let items = contract["items"]
        .as_array()
        .ok_or_else(|| serde_json::Error::custom("Expected an items array."))?;
    let scores = items
        .iter()
        .map(|item| {
            if item.is_null() {
                Ok(None)
            } else if item["kind"] == "score" {
                serde_json::from_value(item["scores"]["42"].clone()).map(Some)
            } else {
                Err(serde_json::Error::custom("Unknown public case."))
            }
        })
        .collect::<serde_json::Result<_>>()?;
    let tail = serde_json::from_value(contract["tail"].clone())?;
    Ok(Envelope { scores, tail })
}

#[test]
fn exchanges_the_shared_public_envelope() {
    let model = deserialize(FIXTURE, from_contract).unwrap();
    assert_eq!(
        model,
        Envelope {
            scores: vec![Some(7), None],
            tail: 9
        }
    );

    let output = serialize(&model, |model| {
        let items: Vec<_> = model
            .scores
            .iter()
            .map(|score| match score {
                Some(score) => json!({"kind":"score", "scores":{"42":score}}),
                None => Value::Null,
            })
            .collect();
        Ok(json!({"items": items, "tail": model.tail}))
    })
    .unwrap();
    let expected: Value = serde_json::from_slice(FIXTURE).unwrap();
    assert_eq!(serde_json::from_slice::<Value>(&output).unwrap(), expected);

    let unknown = std::str::from_utf8(FIXTURE)
        .unwrap()
        .replace("\"score\"", "\"unknown\"");
    let error = deserialize(unknown.as_bytes(), from_contract).unwrap_err();
    assert!(error.to_string().contains("Unknown public case."));
}

#[test]
fn handles_nulls_and_borrowed_dtos_and_rejects_extra_input() {
    let output = serialize("ready", |model| Ok(Some(model))).unwrap();
    let model = deserialize(&output, |dto: Option<&str>| Ok(dto)).unwrap();
    assert_eq!(model, Some("ready"));
    assert_eq!(deserialize(b"null", Ok::<Option<&str>, _>).unwrap(), None);
    assert!(deserialize(b"null {}", Ok::<Option<&str>, _>).is_err());
    assert!(deserialize(b"{", Ok::<Value, _>).is_err());
    assert!(deserialize(b" \t", Ok::<Value, _>).is_err());
}
