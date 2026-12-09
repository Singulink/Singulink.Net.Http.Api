# Singulink.Net.Http.Api Version History

## Version 5.1.1

- Fixed: the directory store could fail the creation of an upload as unavailable while another process, such as a virus scanner, had a file of the new upload open for a moment
- Fixed: the directory store could fail to move a complete upload's file while another process, such as a virus scanner, had it open for a moment

## Version 5.1

- New `ChunkedUploadEndpointOptions.UserIdResolver` to get the user of an upload endpoint's requests from the request instead of the session

## Version 5.0.1

- Fixed: the directory store could leave a finished or deleted upload reading as open when it couldn't remove the upload's record file at the time, such as while another process had it open

## Version 5.0

Breaking changes, mostly in chunked uploads: see [Upgrading to 5.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-5.html).
