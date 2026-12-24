//! Display brightness through WMI's COM API (as the C# build does with System.Management): no PowerShell or other
//! child processes. Call off the UI thread; each call initialises COM for its own thread.
use windows::core::{w, BSTR};
use windows::Win32::System::Com::*;
use windows::Win32::System::Variant::VARIANT;
use windows::Win32::System::Wmi::*;

trait RawByte {
    fn as_raw_byte(&self) -> u8;
}
impl RawByte for VARIANT {
    /// VT_UI1 has no TryFrom in the windows crate: read the byte field of the union.
    fn as_raw_byte(&self) -> u8 {
        unsafe { self.Anonymous.Anonymous.Anonymous.bVal }
    }
}

fn services() -> Option<IWbemServices> {
    unsafe {
        let _ = CoInitializeEx(None, COINIT_MULTITHREADED);
        let loc: IWbemLocator = CoCreateInstance(&WbemLocator, None, CLSCTX_INPROC_SERVER).ok()?;
        let svc = loc.ConnectServer(&BSTR::from("ROOT\\WMI"), &BSTR::new(), &BSTR::new(), &BSTR::new(), 0, &BSTR::new(), None).ok()?;
        let _ = CoSetProxyBlanket(&svc, 10 /* RPC_C_AUTHN_WINNT */, 0 /* RPC_C_AUTHZ_NONE */, None, RPC_C_AUTHN_LEVEL_CALL, RPC_C_IMP_LEVEL_IMPERSONATE, None, EOAC_NONE);
        Some(svc)
    }
}

fn first(svc: &IWbemServices, query: &str) -> Option<IWbemClassObject> {
    unsafe {
        let e = svc.ExecQuery(&BSTR::from("WQL"), &BSTR::from(query), WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY, None).ok()?;
        let mut row = [None];
        let mut n = 0u32;
        let _ = e.Next(WBEM_INFINITE, &mut row, &mut n);
        if n == 0 {
            return None;
        }
        row[0].take()
    }
}

/// Internal panel brightness 0..100, or None when Windows exposes no adjustable display (most desktop monitors).
pub fn brightness() -> Option<i32> {
    let svc = services()?;
    let o = first(&svc, "SELECT CurrentBrightness FROM WmiMonitorBrightness")?;
    unsafe {
        let mut v = VARIANT::default();
        o.Get(w!("CurrentBrightness"), 0, &mut v, None, None).ok()?;
        // uint8 arrives as VT_UI1; read the low byte of the union whatever its integer type.
        i32::try_from(&v).ok().or_else(|| u32::try_from(&v).ok().map(|x| x as i32)).or_else(|| u16::try_from(&v).ok().map(|x| x as i32)).or_else(|| Some(v.as_raw_byte() as i32))
    }
}

/// WmiMonitorBrightnessMethods.WmiSetBrightness(Timeout = 1, Brightness = percent).
pub fn set_brightness(percent: i32) -> bool {
    let Some(svc) = services() else { return false };
    let Some(inst) = first(&svc, "SELECT * FROM WmiMonitorBrightnessMethods") else { return false };
    unsafe {
        let mut path = VARIANT::default();
        if inst.Get(w!("__PATH"), 0, &mut path, None, None).is_err() {
            return false;
        }
        let Ok(path) = BSTR::try_from(&path) else { return false };
        let mut class = None;
        if svc.GetObject(&BSTR::from("WmiMonitorBrightnessMethods"), WBEM_GENERIC_FLAG_TYPE(0), None, Some(&mut class), None).is_err() {
            return false;
        }
        let Some(class) = class else { return false };
        let mut sig = None;
        if class.GetMethod(w!("WmiSetBrightness"), 0, &mut sig, std::ptr::null_mut()).is_err() {
            return false;
        }
        let Some(sig) = sig else { return false };
        let Ok(args) = sig.SpawnInstance(0) else { return false };
        // CIM uint32 travels as VT_I4, uint8 as VT_UI1.
        let _ = args.Put(w!("Timeout"), 0, &VARIANT::from(1i32), 0);
        let _ = args.Put(w!("Brightness"), 0, &VARIANT::from(percent.clamp(0, 100) as u8), 0);
        svc.ExecMethod(&path, &BSTR::from("WmiSetBrightness"), WBEM_GENERIC_FLAG_TYPE(0), None, &args, None, None).is_ok()
    }
}

/// CPU thermal zone temperature in Celsius via WMI, or None if unavailable / denied.
pub fn cpu_temp_c() -> Option<i32> {
    let svc = services()?;
    let o = first(&svc, "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature")?;
    unsafe {
        let mut v = VARIANT::default();
        o.Get(w!("CurrentTemperature"), 0, &mut v, None, None).ok()?;
        let tenths_k = u32::try_from(&v).ok().or_else(|| i32::try_from(&v).ok().map(|x| x as u32))?;
        let c = ((tenths_k as f32 / 10.0) - 273.15).round() as i32;
        (10..=120).contains(&c).then_some(c)
    }
}
