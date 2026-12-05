//! Minimal C-ABI wrapper around `ryd-sdk` for P/Invoke consumers (.NET / `NuGet`).

use std::ffi::{CStr, CString, c_char};
use std::ptr;
use std::sync::Arc;

use crate::{ClusterConfig, ClusterHandle, ClusterMode, default_cluster_config, start_cluster};

/// Opaque handle to a running embedded `ryd` cluster exposed across the C ABI.
#[derive(Debug)]
pub struct RydClusterHandle {
    inner: Arc<ClusterHandle>,
}

/// Starts an embedded `ryd` cluster and returns an opaque handle, or `NULL` on failure.
///
/// # Safety
///
/// - `data_dir`, `bind_address`, and `cluster_name` may be `NULL`, or must point to valid
///   NUL-terminated UTF-8 C strings.
/// - `out_error` may be `NULL`, or must point to valid writable memory for a `*mut c_char`.
///   Any non-`NULL` string written to `*out_error` must be freed with [`ryd_sdk_string_free`].
/// - Non-`NULL` handles returned by this function must be freed with [`ryd_sdk_cluster_free`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_start_cluster(
    data_dir: *const c_char,
    bind_address: *const c_char,
    port: u16,
    cluster_name: *const c_char,
    mode: u32,
    out_error: *mut *mut c_char,
) -> *mut RydClusterHandle {
    // SAFETY: Caller guarantees `out_error` is either NULL or writable.
    unsafe { clear_error(out_error) };

    let config =
        match unsafe { build_config_from_c(data_dir, bind_address, port, cluster_name, mode) } {
            Ok(cfg) => cfg,
            Err(reason) => {
                // SAFETY: Caller guarantees `out_error` is either NULL or writable.
                unsafe { write_error(out_error, &reason) };
                return ptr::null_mut();
            },
        };

    match start_cluster(config) {
        Ok(handle) => Box::into_raw(Box::new(RydClusterHandle { inner: handle })),
        Err(err) => {
            // SAFETY: Caller guarantees `out_error` is either NULL or writable.
            unsafe { write_error(out_error, &err.to_string()) };
            ptr::null_mut()
        },
    }
}

/// Returns the HTTPS base URL of the API server as a newly allocated NUL-terminated UTF-8 string.
///
/// # Safety
///
/// - `handle` must be a valid non-`NULL` pointer returned by [`ryd_sdk_start_cluster`] (or `NULL`,
///   in which case `NULL` is returned).
/// - Non-`NULL` returned strings must be freed with [`ryd_sdk_string_free`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_cluster_api_server_url(
    handle: *const RydClusterHandle,
) -> *mut c_char {
    if handle.is_null() {
        return ptr::null_mut();
    }
    // SAFETY: Caller guarantees `handle` is a live `RydClusterHandle` pointer.
    let cluster = unsafe { &*handle };
    into_c_char(&cluster.inner.api_server_url())
}

/// Returns a self-contained admin kubeconfig YAML as a newly allocated NUL-terminated UTF-8 string.
///
/// # Safety
///
/// - `handle` must be a valid non-`NULL` pointer returned by [`ryd_sdk_start_cluster`] (or `NULL`,
///   in which case `NULL` is returned).
/// - Non-`NULL` returned strings must be freed with [`ryd_sdk_string_free`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_cluster_kubeconfig_yaml(
    handle: *const RydClusterHandle,
) -> *mut c_char {
    if handle.is_null() {
        return ptr::null_mut();
    }
    // SAFETY: Caller guarantees `handle` is a live `RydClusterHandle` pointer.
    let cluster = unsafe { &*handle };
    into_c_char(&cluster.inner.kubeconfig_yaml())
}

/// Returns the cluster root CA certificate in PEM format as a newly allocated NUL-terminated UTF-8 string.
///
/// # Safety
///
/// - `handle` must be a valid non-`NULL` pointer returned by [`ryd_sdk_start_cluster`] (or `NULL`,
///   in which case `NULL` is returned).
/// - Non-`NULL` returned strings must be freed with [`ryd_sdk_string_free`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_cluster_ca_cert_pem(
    handle: *const RydClusterHandle,
) -> *mut c_char {
    if handle.is_null() {
        return ptr::null_mut();
    }
    // SAFETY: Caller guarantees `handle` is a live `RydClusterHandle` pointer.
    let cluster = unsafe { &*handle };
    into_c_char(&cluster.inner.ca_cert_pem())
}

/// Stops the embedded cluster idempotently. Returns `0` on success, `-1` on error.
///
/// # Safety
///
/// - `handle` must be a valid pointer returned by [`ryd_sdk_start_cluster`] (or `NULL`).
/// - `out_error` may be `NULL`, or must point to valid writable memory for a `*mut c_char`.
///   Any non-`NULL` string written to `*out_error` must be freed with [`ryd_sdk_string_free`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_cluster_stop(
    handle: *const RydClusterHandle,
    out_error: *mut *mut c_char,
) -> i32 {
    // SAFETY: Caller guarantees `out_error` is either NULL or writable.
    unsafe { clear_error(out_error) };

    if handle.is_null() {
        // SAFETY: Caller guarantees `out_error` is either NULL or writable.
        unsafe { write_error(out_error, "cluster handle must not be null") };
        return -1;
    }

    // SAFETY: Caller guarantees `handle` is a live `RydClusterHandle` pointer.
    let cluster = unsafe { &*handle };
    match cluster.inner.stop() {
        Ok(()) => 0,
        Err(err) => {
            // SAFETY: Caller guarantees `out_error` is either NULL or writable.
            unsafe { write_error(out_error, &err.to_string()) };
            -1
        },
    }
}

/// Frees a cluster handle previously returned by [`ryd_sdk_start_cluster`].
///
/// # Safety
///
/// - `handle` must be `NULL` or a pointer returned by [`ryd_sdk_start_cluster`] that has not
///   already been freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_cluster_free(handle: *mut RydClusterHandle) {
    if !handle.is_null() {
        // SAFETY: Caller guarantees `handle` was allocated by `Box::into_raw` and is freed once.
        unsafe {
            drop(Box::from_raw(handle));
        }
    }
}

/// Frees a string previously returned by a `ryd_sdk_*` function.
///
/// # Safety
///
/// - `ptr` must be `NULL` or a string pointer returned by a `ryd_sdk_*` function that has not
///   already been freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ryd_sdk_string_free(ptr: *mut c_char) {
    if !ptr.is_null() {
        // SAFETY: Caller guarantees `ptr` was allocated by `CString::into_raw` and is freed once.
        unsafe {
            drop(CString::from_raw(ptr));
        }
    }
}

unsafe fn build_config_from_c(
    data_dir: *const c_char,
    bind_address: *const c_char,
    port: u16,
    cluster_name: *const c_char,
    mode: u32,
) -> Result<ClusterConfig, String> {
    let mut cfg = default_cluster_config();
    cfg.data_dir = unsafe { c_str_to_option_string(data_dir, "data_dir")? };
    if let Some(addr) = unsafe { c_str_to_option_string(bind_address, "bind_address")? } {
        cfg.bind_address = addr;
    }
    cfg.port = port;
    if let Some(name) = unsafe { c_str_to_option_string(cluster_name, "cluster_name")? } {
        cfg.cluster_name = name;
    }
    cfg.mode = match mode {
        0 => ClusterMode::ControlPlane,
        1 => ClusterMode::FullNode,
        other => return Err(format!("invalid cluster mode {other} (expected 0 or 1)")),
    };
    Ok(cfg)
}

unsafe fn c_str_to_option_string(
    ptr: *const c_char,
    field: &str,
) -> Result<Option<String>, String> {
    if ptr.is_null() {
        return Ok(None);
    }
    // SAFETY: Caller guarantees non-NULL pointers are valid NUL-terminated C strings.
    let cstr = unsafe { CStr::from_ptr(ptr) };
    let text = cstr
        .to_str()
        .map_err(|err| format!("{field} is not valid UTF-8: {err}"))?;
    Ok(Some(text.to_owned()))
}

unsafe fn clear_error(out_error: *mut *mut c_char) {
    if !out_error.is_null() {
        // SAFETY: Caller guarantees `out_error` is writable.
        unsafe { *out_error = ptr::null_mut() };
    }
}

unsafe fn write_error(out_error: *mut *mut c_char, message: &str) {
    if !out_error.is_null() {
        // SAFETY: Caller guarantees `out_error` is writable.
        unsafe { *out_error = into_c_char(message) };
    }
}

fn into_c_char(value: &str) -> *mut c_char {
    let sanitized = value.replace('\0', "");
    CString::new(sanitized)
        .expect("NUL bytes stripped")
        .into_raw()
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn c_abi_rejects_invalid_mode_and_null_handle() {
        let mut err_ptr: *mut c_char = ptr::null_mut();
        // SAFETY: `err_ptr` is valid writable storage and NULL config strings use defaults.
        let handle = unsafe {
            ryd_sdk_start_cluster(
                ptr::null(),
                ptr::null(),
                0,
                ptr::null(),
                99,
                &raw mut err_ptr,
            )
        };
        assert!(handle.is_null());
        assert!(!err_ptr.is_null());
        // SAFETY: `err_ptr` was allocated by `ryd_sdk_start_cluster`.
        let err_msg = unsafe { CStr::from_ptr(err_ptr) }
            .to_str()
            .expect("valid utf8")
            .to_owned();
        assert!(err_msg.contains("invalid cluster mode"));
        // SAFETY: freeing the allocated error string once.
        unsafe { ryd_sdk_string_free(err_ptr) };

        let mut stop_err: *mut c_char = ptr::null_mut();
        // SAFETY: passing NULL handle with valid `out_error`.
        let rc = unsafe { ryd_sdk_cluster_stop(ptr::null(), &raw mut stop_err) };
        assert_eq!(rc, -1);
        assert!(!stop_err.is_null());
        // SAFETY: freeing the allocated error string once.
        unsafe { ryd_sdk_string_free(stop_err) };
    }

    #[test]
    fn c_abi_lifecycle_starts_queries_and_stops_cluster() {
        let mut err_ptr: *mut c_char = ptr::null_mut();
        // SAFETY: NULL config strings select defaults; `err_ptr` is valid writable storage.
        let handle = unsafe {
            ryd_sdk_start_cluster(
                ptr::null(),
                ptr::null(),
                0,
                ptr::null(),
                0,
                &raw mut err_ptr,
            )
        };
        assert!(err_ptr.is_null());
        assert!(!handle.is_null());

        // SAFETY: `handle` is live and non-null.
        let url_ptr = unsafe { ryd_sdk_cluster_api_server_url(handle) };
        // SAFETY: `handle` is live and non-null.
        let kc_ptr = unsafe { ryd_sdk_cluster_kubeconfig_yaml(handle) };
        // SAFETY: `handle` is live and non-null.
        let ca_ptr = unsafe { ryd_sdk_cluster_ca_cert_pem(handle) };

        assert!(!url_ptr.is_null());
        assert!(!kc_ptr.is_null());
        assert!(!ca_ptr.is_null());

        // SAFETY: pointers were returned as valid NUL-terminated UTF-8 strings.
        let url = unsafe { CStr::from_ptr(url_ptr) }
            .to_str()
            .unwrap()
            .to_owned();
        // SAFETY: pointers were returned as valid NUL-terminated UTF-8 strings.
        let kc = unsafe { CStr::from_ptr(kc_ptr) }
            .to_str()
            .unwrap()
            .to_owned();
        // SAFETY: pointers were returned as valid NUL-terminated UTF-8 strings.
        let ca = unsafe { CStr::from_ptr(ca_ptr) }
            .to_str()
            .unwrap()
            .to_owned();

        assert!(url.starts_with("https://"));
        assert!(kc.contains(&url));
        assert!(ca.contains("BEGIN CERTIFICATE"));

        // SAFETY: freeing strings once.
        unsafe {
            ryd_sdk_string_free(url_ptr);
            ryd_sdk_string_free(kc_ptr);
            ryd_sdk_string_free(ca_ptr);
        }

        // SAFETY: stopping and freeing handle once.
        unsafe {
            assert_eq!(ryd_sdk_cluster_stop(handle, &raw mut err_ptr), 0);
            assert!(err_ptr.is_null());
            assert_eq!(ryd_sdk_cluster_stop(handle, &raw mut err_ptr), 0);
            assert!(err_ptr.is_null());
            ryd_sdk_cluster_free(handle);
        }
    }
}
