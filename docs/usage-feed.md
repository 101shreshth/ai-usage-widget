# Usage feed format

Any tool can appear on the widget by offering a small piece of JSON. Press **+**, choose **Usage file or address**, and give either:

- the path of a file on your PC, read every 30 seconds, or
- an `https` address, or an `http` address on your own PC, read every 10 minutes.

**Make an example file** on that screen writes one you can edit.

## Example

```json
{
  "plan": "Free",
  "text": "Any short line you want on the card",
  "limits": [
    { "label": "Daily", "used": 40, "limit": 100, "hours": 24, "resetsAt": "2027-01-02T00:00:00Z" }
  ],
  "tokens": [
    { "time": "2027-01-01T09:30:00Z", "model": "my-model", "input": 1200, "output": 350, "cached": 0 }
  ]
}
```

Every field is optional.

To show credits or spending instead, which puts the card on that tab:

```json
{
  "credits": { "left": 412.5, "unit": "credits" },
  "uses": [ { "time": "2027-01-01T09:30:00Z", "name": "Video", "credits": 20 } ]
}
```

```json
{
  "spend": [ { "time": "2027-01-01", "model": "my-model", "usd": 1.25 } ]
}
```

## Fields

| Field | Meaning |
| --- | --- |
| `plan` | Small text beside the name |
| `text` | A line under the bars |
| `limits` | One bar for each entry |
| `tokens` | One entry for each reply, added to the chart and the model list |
| `credits` | What is left: `left`, and `unit` if it isn't credits. Use `$` as the unit for money |
| `uses` | What used the credits: `time`, `name` and `credits`. Draws a chart of the last 30 days |
| `spend` | Money spent: `time`, `model` and `usd`. Added to the chart on the API costs tab, for the last 31 days |
| `tab` | `overview`, `credits` or `api`, if the card should go somewhere else |

### In `limits`

| Field | Meaning |
| --- | --- |
| `label` | Name of the limit, such as `Daily` |
| `percent` | Percent used. Leave it out if you give `used` and `limit` |
| `used`, `limit` | Any unit, as long as both use the same one |
| `resetsAt` | When it resets, as an ISO 8601 time |
| `hours` | Length of the whole window. With `resetsAt`, this turns on the notch and the pace line |

### In `tokens`

| Field | Meaning |
| --- | --- |
| `time` | When the reply was made, as an ISO 8601 time |
| `model` | Model name. The link's name is used if you leave it out |
| `input`, `output` | New tokens |
| `cached` | Tokens read from a cache |

Send the full list each time. The widget replaces what it had, so nothing is counted twice.
