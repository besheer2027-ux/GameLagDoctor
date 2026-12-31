# CI workflow, parked here

GitHub refuses to let the vault token push files under `.github/workflows` because it has only the
`repo` scope. This file is the exact workflow that belongs at `.github/workflows/native-cpp.yml`:
either the token gains the `workflow` scope and the file is moved there, or it is created from this
content in the web editor. Nothing else about it is provisional.
