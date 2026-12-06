<div class="article">

# Upload Format

This article specifies the requests and responses of chunked uploads, so that clients built without the toolkit can upload files to an upload endpoint, and so that the behavior that the toolkit's client relies on is explicit.

### Overview

An upload endpoint at `{path}`, such as `folders/5/files`, has these requests:

| Request | Body | Success |
| --- | --- | --- |
| `POST {path}/uploads` | JSON creation | `201 Created`, or `200 OK` for a repeated creation, with the upload as JSON |
| `PUT {path}/uploads/{id}` | A chunk's bytes | `204 No Content` |
| `GET {path}/uploads/{id}` | none | `200 OK` with the upload's status as JSON |
| `POST {path}/uploads/{id}/complete` | none | `200 OK` with a [streaming response](streaming-format.md) |
| `DELETE {path}/uploads/{id}` | none | `204 No Content`, even for an upload that does not exist yet, or `202 Accepted` while the handler runs (see [Cancelling an Upload](#cancelling-an-upload)) |
| `POST {path}/uploads/direct` | The file | `201 Created`, or `200 OK` for a repeated request, with a [streaming response](streaming-format.md), as the completion's |

Every request is a request of a signed-in user, with the session cookie and the user ID precondition as for any endpoint, so each can also fail with `401` (`sign-in-required`), `403` (`origin-blocked`), `412` and `428` (see [Error Response Format](error-format.md)). On an endpoint that gets its user from the request instead (see [User IDs from the request](../guides/uploads.md#user-ids-from-the-request)), a request carries what the app reads its user from in place of the session, and can fail with `403` (`origin-blocked`) and the app's own errors rather than `401`, `412` and `428`. An upload belongs to the user who created it, and to the endpoint and route values it was created at: every later request for it is a request of that user, to that `{path}`.

The client chooses the upload's `{id}`, a GUID, in its creation (see [Creating an Upload](#creating-an-upload)). IDs are the user's: uploads of different users can have the same ID. The creation and the completion take the app's query string, which the endpoint's validator and handler bind, and the client sends the same one to both.

A file can also be uploaded directly, in one request that creates and completes the upload (see [Direct Uploads](#direct-uploads)).

JSON is UTF-8 with camelCase property names, and properties whose value is `null` can be left out. Errors are in the toolkit's [error format](error-format.md), and the errors of uploads have the error codes of <xref:Singulink.Net.Http.Api.UploadErrorCodes> (see [Errors](#errors)).

## Creating an Upload

The body of `POST {path}/uploads` is an <xref:Singulink.Net.Http.Api.DataContracts.CreateUploadCommand>, with the content type `application/json`:

```json
{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","fileName":"video.mp4","length":12345678,"contentType":"video/mp4","chunkSize":5242880,"command":{"folderId":5}}
```

| Property | Required | Meaning |
| --- | --- | --- |
| `id` | no | The upload's ID: a GUID other than the empty one, which the client chooses at random. So a creation made again gets the same upload, and the client can cancel the upload before the service has answered (see below). Without it, the service chooses one. |
| `fileName` | yes | The file's name, of 1 to 255 characters, not only white space. |
| `length` | yes | The file's length in bytes, 0 or more. The upload has exactly this many bytes. |
| `contentType` | no | The file's content type, of up to 255 characters. |
| `chunkSize` | no | The chunk size the client asks for, more than 0. The service keeps it within its bounds, which are always within 5 MiB to 64 MiB. Without it, the service chooses its default. |
| `command` | no | The app's command, any JSON value, which the endpoint reads with its own contract. |
| `idempotencyKey` | no | The key of a 4.x client, of 1 to 128 characters; such a client sends no `id`. The service makes the upload's ID from the key, so that the creation made again gets the same upload. A creation with an `id` ignores it. |

The body can be up to 64 KiB long.

The response is an <xref:Singulink.Net.Http.Api.DataContracts.UploadSession>, with a `Location` header with the upload's path:

```text
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /folders/5/files/uploads/0f8fad5b-d9cb-469f-a165-70867728950e

{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","chunkSize":5242880,"expiresUtc":"2026-10-24T12:30:00Z"}
```

`id` is the upload ID: the creation's, or one that the service chose, a GUID in its 36-character form. `chunkSize` is the chunk size the service chose, which can differ from the one the client asked for. `expiresUtc` is the time the upload expires if no chunk arrives before it.

A creation with the `id` of an upload of the user is answered as follows. Of several creations with the same ID, even at the same time, one creates the upload:

| Creation with the `id` of an upload of the user | Answer |
| --- | --- |
| For the same endpoint, route values, query string (other than the user ID precondition), file name, length, content type and command | That upload, with `200 OK`. It can be receiving chunks, running its handler or finished, as its status says. |
| With another endpoint, query string, file or command | `409` (`upload-id-conflict`), or `409` (`upload-key-conflict`) for an ID made from an `idempotencyKey`. |
| While an upload with the ID is being removed, such as one that was cancelled a moment ago | The service waits for a few seconds, and then fails with `503` (`upload-creation-pending`) and a `Retry-After` header. |

An ID is free again once its upload is deleted, or once the upload has finished and its outcome is no longer kept. An `id` that is not a GUID fails with `400` (`upload-creation-unreadable`), and the empty GUID with `400` (`upload-invalid`).

## Sending Chunks

The file is sent in chunks of `chunkSize` bytes, except the last, which has the rest of the file. Chunk `i` starts at byte `i * chunkSize`. A file of length 0 has no chunks.

Each chunk is a `PUT {path}/uploads/{id}` with a `Content-Range` header that covers exactly the chunk, and the chunk's bytes as the body, with the content type `application/octet-stream`:

```text
PUT /folders/5/files/uploads/q8Xb2v...?if-userId=42 HTTP/1.1
Content-Type: application/octet-stream
Content-Range: bytes 5242880-10485759/12345678
Content-Length: 5242880

(the chunk's bytes)
```

The range is `bytes {first}-{last}/{length}`, where `first` is the chunk's first byte, `last` its last byte and `length` the file's length. The body has exactly the bytes of the range, and a `Content-Length` header, if the request has one, has their number. The response is `204 No Content` once the chunk is stored.

Sending a chunk again stores it again, so a chunk whose response did not arrive is sent again. A chunk that is sent again is missing until it is stored, and stays missing if its request fails.

Chunks can be sent in any order, and several at once. A chunk that arrives once the handler's run has started fails with `409` (`upload-closed`), even while it is being stored, and the upload's file stays as it was. The client then completes the upload, which attaches to the run or gets its outcome.

When the service rejects a chunk before it has stored it, it reads the chunk's body before it answers, if the body is no longer than 64 MiB, for up to a minute. That way a client that is still sending the body gets the error rather than a closed connection.

## Status

`GET {path}/uploads/{id}` returns an <xref:Singulink.Net.Http.Api.DataContracts.UploadStatus>:

```json
{"state":"Receiving","length":12345678,"chunkSize":5242880,"missingChunks":[{"first":0,"last":0}],"expiresUtc":"2026-10-24T12:30:00Z"}
```

| Property | Meaning |
| --- | --- |
| `state` | `Receiving` while the upload receives chunks, `Processing` while its handler runs, and `Completed` once the handler has finished and its outcome is kept. |
| `length` | The file's length. |
| `chunkSize` | The chunk size. |
| `missingChunks` | The ranges of the indexes of the chunks that have not arrived, in ascending order, with `first` and `last` included. Empty once all have arrived. |
| `expiresUtc` | While the upload is receiving chunks, the time it expires if no chunk arrives before it. While its handler runs, the time the handler is stopped if it is still running. Once it has finished, the time its outcome is no longer kept. |

## Completing an Upload

`POST {path}/uploads/{id}/complete` runs the endpoint's handler once all chunks have arrived. A chunk that is being stored, even one that is sent again, is missing until it is stored, so a completion meanwhile fails with `409` (`upload-incomplete`).

Its query string must be the same as the creation's, apart from the user ID precondition. A completion with another one fails with `409` (`upload-query-mismatch`). The response is a [streaming response](streaming-format.md): the handler's items, or its single result as one item, then the end record.

While the handler produces nothing, the response has a ping record at the endpoint's ping interval, 10 seconds by default, and the first ping starts the response, with its headers.

The handler runs at most once. A completion request for an upload whose handler is running, or has finished, does not run it again:

- While the handler runs on the server that the request reaches, the response has the latest item, then the items that follow, and the end. A client that reads more than 16 items behind the handler misses the oldest of them.
- While it runs on another server, the response has ping records until it has finished, then its outcome. If the server that the request reaches stops meanwhile, the request fails with `503` (`upload-server-stopping`) and a `Retry-After` header.
- Once it has finished, the response has its outcome: its last item, if it produced one, and the end record, or its error.

The outcome is kept for an hour by default. So a client whose completion response broke off, or never arrived, makes the request again and gets the run's items or its outcome, however often it does.

The handler keeps running when the client disconnects. An upload whose handler stops before it finishes, because the service stopped or failed or the handler ran past its time limit, ends with a `500` with the error code `upload-interrupted`, which is its outcome. The handler does not run again, and the file is uploaded again to retry.

A handler that reports that it cannot run at the moment, with a `503`, leaves the upload with all its chunks and its file, so the next completion request runs it again.

An error before the response's first record is a regular error response, and one after it an error record, as in any streaming response.

## Direct Uploads

`POST {path}/uploads/direct` uploads a file directly, in one request: it creates an upload, stores its body as the upload's one chunk, and completes the upload. Its query string is the app's, as for the creation and the completion. The values of a creation are in a header, as the same JSON as the body of a creation:

```text
POST /folders/5/files/uploads/direct?if-userId=42 HTTP/1.1
Content-Type: application/octet-stream
Content-Length: 2345678
Upload-Creation: eyJmaWxlTmFtZSI6InBob3RvLmpwZyIsImxlbmd0aCI6MjM0NTY3OH0

(the file's bytes)
```

| Header | Required | Meaning |
| --- | --- | --- |
| `Upload-Creation` | yes | The creation: its JSON in UTF-8, base64url-encoded with or without padding, of up to 8 KiB. A longer one fails with `431` (`upload-creation-header-too-large`). It has the properties of the body of a creation, and `chunkSize` isn't used. |
| `Content-Length` | no | The file's length, which must be the `length` of the creation. A body sent with chunked transfer encoding has none. |

The `Content-Type` of the request isn't read. Before it stores the body, the service checks the values, runs the endpoint's validator and checks the limits, as for a creation. It reads the body of a rejected request before it answers, if the body is no longer than 64 MiB, for up to a minute, as for a chunk.

The file can be as long as the service's largest chunk, whose size is set between 5 MiB and 64 MiB and is 64 MiB by default. A longer file fails with `413` (`upload-direct-too-large`), and is uploaded with the requests of a creation, its chunks and a completion.

The response is the completion's [streaming response](streaming-format.md). Its status is `201 Created`, or `200 OK` for a request that got the upload of an earlier one, and its `Location` header has the upload's path, `{path}/uploads/{id}`. It starts with a ping record once the file is stored, so a client has the path before any error of the completion.

From then on, the upload is an upload in chunks. A client whose response broke off makes `POST {path}/uploads/{id}/complete`, which gets the run's items or its outcome. If the completion fails with `409` (`upload-incomplete`), the client sends the chunk again, of the chunk size of the upload's status.

A request with the ID of an earlier one gets the upload that it created, as a creation does:

| Request with the ID of | Does |
| --- | --- |
| An upload that receives its file | Stores its own body as the chunk again. |
| An upload whose handler has started | Attaches to the run or gets the outcome. |
| An upload in chunks | Reads its body without storing it, and its response ends with `409` (`upload-incomplete`) while chunks are missing. |

A body that fails or a client that disconnects leaves the upload as it is, as for a chunk. A request made again with the ID stores the body again and completes the upload.

A client that got no response either makes the request again with the same ID, or cancels the upload with `DELETE {path}/uploads/{id}`. It can cancel even while the request still runs on the service, or before it reaches the service, such as while a proxy holds it until it has the whole body (see [Cancelling an Upload](#cancelling-an-upload)). An upload whose client vanishes expires like any other.

A service that has no direct uploads answers with a `404` or a `405` without an error of the toolkit, and a server or a proxy in front of a service can answer the request with an error of its own. A client then uploads the file with the three requests instead, with the same ID:

- after a `4xx` that is not an error of the toolkit, other than a `408`;
- after a `429` in any format.

A rejection that holds for the three requests too repeats on them.

## Cancelling an Upload

`DELETE {path}/uploads/{id}` cancels the upload. A handler that has returned has finished, and the cancellation doesn't undo it:

- `204 No Content`: the upload does not exist, or its handler isn't running. The upload is deleted, and no handler runs for it. Later requests for the upload fail with `404` (`upload-not-found`). The cancellation is kept for a while, even for an ID that has no upload yet (for 2 minutes in that case). So a request that creates the upload afterwards, such as a direct upload that arrives late, still creates it, but the handler doesn't start: its response ends with `409` (`upload-cancelled`).
- `202 Accepted`: the handler is running, and its cancellation token is cancelled. If the handler stops without finishing, the upload is deleted and the completion requests attached to the run end with `409` (`upload-cancelled`). If it finishes all the same, its outcome stands, and the completion requests get it as usual.
- `409 Conflict` (`upload-finished`): the upload has finished, and its outcome is kept.
- `404 Not Found` (`upload-not-found`): the ID can't be an upload's, as for the other requests of an upload.
- `503 Service Unavailable` (`upload-cancellation-unavailable`): the service could not write the cancellation, and makes no change. With a `Retry-After` header.

After a `202` or a `409`, a client that wants to know how the upload ended makes its completion and reads it to the end: a result or an outcome means that the handler finished, and `409` (`upload-cancelled`) or `404` (`upload-not-found`) that it didn't. After a `204`, it knows that no handler ran.

## Errors

The errors of uploads have the error codes of <xref:Singulink.Net.Http.Api.UploadErrorCodes>, which these requests can report. [Upload Codes](error-codes.md#upload-codes) says when each is reported:

| Error code | Status | Request |
| --- | --- | --- |
| `upload-invalid` | 400 | Creation and direct upload |
| `upload-creation-unreadable` | 400 | Creation and direct upload |
| `upload-creation-not-json` | 415 | Creation |
| `upload-creation-too-large` | 413 | Creation |
| `upload-creation-header-too-large` | 431 | Direct upload |
| `upload-too-large` | 413 | Creation |
| `upload-exceeds-size-limit` | 413 | Creation |
| `upload-direct-too-large` | 413 | Direct upload |
| `upload-limit-reached` | 429 | Creation and direct upload |
| `upload-size-limit-reached` | 429 | Creation and direct upload |
| `upload-storage-full` | 503 | Creation and direct upload |
| `upload-id-conflict` | 409 | Creation and direct upload |
| `upload-key-conflict` | 409 | Creation |
| `upload-creation-pending` | 503 | Creation and direct upload |
| `upload-not-found` | 404 | Chunk, status, completion and direct upload |
| `upload-chunk-invalid` | 400 | Chunk and direct upload |
| `upload-closed` | 409 | Chunk |
| `upload-incomplete` | 409 | Completion |
| `upload-query-mismatch` | 409 | Completion |
| `upload-server-stopping` | 503 | Completion |
| `upload-store-unavailable` | 503 | Any |
| `upload-cancelled` | 409 | Completion |
| `upload-finished` | 409 | Cancellation |
| `upload-cancellation-unavailable` | 503 | Cancellation and completion |
| `upload-interrupted` | 500 | Completion |
| `upload-outcome-unreadable` | 500 | Completion |

The errors of a creation, of a chunk and of a completion are also the errors of a direct upload: error responses until its response starts, and error records after it. Errors of the app's validator, at the creation, and of its handler, at the completion, are the app's own.

## Further Reading

These articles cover the related topics in more depth:

- [Receiving Uploads](../guides/uploads.md) - Upload endpoints on the service.
- [Uploading From Client Apps](../guides/uploads-client.md) - Sending files with the toolkit's client.
- [Streaming Response Format](streaming-format.md) - The records of the completion's response.

</div>
