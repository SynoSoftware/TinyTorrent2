#include "Desktop/Accessibility.h"
#include <optional>
#include <string>
#include <utility>
#include <vector>
#include <oleacc.h>
#include <UIAutomation.h>
#include <servprov.h>
#include <oleauto.h>
#include <wrl.h>

namespace tt::desktop
{
// MSAA's simple children expose a popup window's painted parts without a
// second control tree; Windows' MSAA-to-UIA proxy makes them available to UI
// Automation clients, and IAccessibleEx adds the AutomationId that MSAA lacks.
// The source decides every part, its state and what it does; this class only
// answers in those terms.
class Accessibility::Provider final : public Microsoft::WRL::RuntimeClass<
    Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>,
    Microsoft::WRL::ChainInterfaces<IAccessible, IDispatch>, IServiceProvider, IAccessibleEx,
    IRawElementProviderSimple>
{
public:
    Provider(Source& source, HWND window) : source_(&source), window_(window)
    {
        CreateStdAccessibleObject(window, OBJID_CLIENT, IID_PPV_ARGS(&standard_));
    }

    // UI Automation needs a separate object for each child of `parent`.
    Provider(Microsoft::WRL::ComPtr<Provider> parent, long child)
        : window_(parent->window_), standard_(parent->standard_), parent_(std::move(parent)), child_(child)
    {
    }

    void Disconnect() { source_ = nullptr; }

    HRESULT STDMETHODCALLTYPE GetTypeInfoCount(UINT* count) override
    {
        return standard_ ? standard_->GetTypeInfoCount(count) : E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE GetTypeInfo(UINT index, LCID locale, ITypeInfo** info) override
    {
        return standard_ ? standard_->GetTypeInfo(index, locale, info) : E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE GetIDsOfNames(REFIID iid, LPOLESTR* names, UINT count, LCID locale,
        DISPID* ids) override
    {
        return standard_ ? standard_->GetIDsOfNames(iid, names, count, locale, ids) : E_NOTIMPL;
    }
    HRESULT STDMETHODCALLTYPE Invoke(DISPID id, REFIID iid, LCID locale, WORD flags,
        DISPPARAMS* parameters, VARIANT* result, EXCEPINFO* exception, UINT* error) override
    {
        Microsoft::WRL::ComPtr<ITypeInfo> info;
        auto status = GetTypeInfo(0, locale, &info);
        return SUCCEEDED(status) ? DispInvoke(static_cast<IAccessible*>(this), info.Get(), id, flags,
            parameters, result, exception, error) : status;
    }
    HRESULT STDMETHODCALLTYPE get_accParent(IDispatch** parent) override
    {
        if (!parent)
        {
            return E_POINTER;
        }
        *parent = nullptr;
        if (!Owner())
        {
            return CO_E_OBJNOTCONNECTED;
        }
        return standard_ ? standard_->get_accParent(parent) : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE get_accChildCount(long* count) override
    {
        if (!count)
        {
            return E_POINTER;
        }
        auto owner = Owner();
        *count = owner ? static_cast<long>(owner->Elements().size()) - 1 : 0;
        return owner ? S_OK : CO_E_OBJNOTCONNECTED;
    }
    HRESULT STDMETHODCALLTYPE get_accChild(VARIANT child, IDispatch** object) override
    {
        if (!object)
        {
            return E_POINTER;
        }
        *object = nullptr;
        if (!Find(child))
        {
            return E_INVALIDARG;
        }
        return child.lVal == CHILDID_SELF ? QueryInterface(IID_PPV_ARGS(object)) : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE get_accName(VARIANT child, BSTR* name) override
    {
#ifdef _DEBUG
        // Shows which thread and apartment serve accessibility, which must be
        // the window's thread in its single-threaded apartment.
        APTTYPE apartment{};
        APTTYPEQUALIFIER qualifier{};
        std::wstring kind = L"none";
        if (SUCCEEDED(CoGetApartmentType(&apartment, &qualifier)))
        {
            kind = std::to_wstring(static_cast<int>(apartment)) + L"." + std::to_wstring(static_cast<int>(qualifier));
        }
        OutputDebugStringW((L"TinyTorrent accessibility: thread " + std::to_wstring(GetCurrentThreadId()) +
            L", window thread " + std::to_wstring(GetWindowThreadProcessId(window_, nullptr)) + L", apartment " +
            kind + L"\n").c_str());
#endif
        auto element = Find(child);
        return element ? Text(element->name, name) : Missing(name);
    }
    HRESULT STDMETHODCALLTYPE get_accValue(VARIANT, BSTR* value) override { return Empty(value); }
    HRESULT STDMETHODCALLTYPE get_accDescription(VARIANT child, BSTR* text) override
    {
        auto element = Find(child);
        return element ? Text(element->description, text) : Missing(text);
    }
    HRESULT STDMETHODCALLTYPE get_accHelp(VARIANT, BSTR* text) override { return Empty(text); }
    HRESULT STDMETHODCALLTYPE get_accKeyboardShortcut(VARIANT, BSTR* text) override { return Empty(text); }
    HRESULT STDMETHODCALLTYPE get_accHelpTopic(BSTR* file, VARIANT, long* topic) override
    {
        if (!topic)
        {
            return E_POINTER;
        }
        *topic = -1;
        return Empty(file);
    }
    HRESULT STDMETHODCALLTYPE get_accRole(VARIANT child, VARIANT* role) override
    {
        return Number(child, role, &Element::role);
    }
    HRESULT STDMETHODCALLTYPE get_accState(VARIANT child, VARIANT* state) override
    {
        return Number(child, state, &Element::state);
    }
    HRESULT STDMETHODCALLTYPE get_accFocus(VARIANT* focus) override
    {
        if (!focus)
        {
            return E_POINTER;
        }
        VariantInit(focus);
        auto owner = Owner();
        if (!owner)
        {
            return CO_E_OBJNOTCONNECTED;
        }
        auto focused = owner->FocusedChild();
        if (!focused)
        {
            return S_FALSE;
        }
        focus->vt = VT_I4;
        focus->lVal = *focused;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_accSelection(VARIANT* selection) override
    {
        if (!selection)
        {
            return E_POINTER;
        }
        VariantInit(selection);
        auto owner = Owner();
        if (!owner)
        {
            return CO_E_OBJNOTCONNECTED;
        }
        auto elements = owner->Elements();
        for (std::size_t child = 1; child < elements.size(); ++child)
        {
            if (elements[child].state & STATE_SYSTEM_SELECTED)
            {
                selection->vt = VT_I4;
                selection->lVal = static_cast<long>(child);
                return S_OK;
            }
        }
        return S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE get_accDefaultAction(VARIANT child, BSTR* action) override
    {
        auto element = Find(child);
        return element ? Text(element->defaultAction, action) : Missing(action);
    }
    HRESULT STDMETHODCALLTYPE accSelect(long flags, VARIANT child) override
    {
        if (!Find(child) || !flags || (flags & ~(SELFLAG_TAKEFOCUS | SELFLAG_TAKESELECTION)))
        {
            return E_INVALIDARG;
        }
        return Owner()->Select(child.lVal, flags) ? S_OK : DISP_E_MEMBERNOTFOUND;
    }
    HRESULT STDMETHODCALLTYPE accLocation(long* left, long* top, long* width, long* height,
        VARIANT child) override
    {
        if (!left || !top || !width || !height)
        {
            return E_POINTER;
        }
        *left = *top = *width = *height = 0;
        auto element = Find(child);
        if (!element)
        {
            return E_INVALIDARG;
        }
        auto bounds = element->bounds;
        MapWindowPoints(window_, nullptr, reinterpret_cast<POINT*>(&bounds), 2);
        *left = bounds.left;
        *top = bounds.top;
        *width = bounds.right - bounds.left;
        *height = bounds.bottom - bounds.top;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE accNavigate(long direction, VARIANT start, VARIANT* destination) override
    {
        if (!destination)
        {
            return E_POINTER;
        }
        VariantInit(destination);
        if (!Find(start))
        {
            return E_INVALIDARG;
        }
        long child = 0;
        auto count = static_cast<long>(Owner()->Elements().size()) - 1;
        if (start.lVal == CHILDID_SELF && direction == NAVDIR_FIRSTCHILD)
        {
            child = 1;
        }
        else if (start.lVal == CHILDID_SELF && direction == NAVDIR_LASTCHILD)
        {
            child = count;
        }
        else if (start.lVal && (direction == NAVDIR_NEXT || direction == NAVDIR_DOWN))
        {
            child = start.lVal + 1;
        }
        else if (start.lVal && (direction == NAVDIR_PREVIOUS || direction == NAVDIR_UP))
        {
            child = start.lVal - 1;
        }
        if (child < 1 || child > count)
        {
            return S_FALSE;
        }
        destination->vt = VT_I4;
        destination->lVal = child;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE accHitTest(long x, long y, VARIANT* child) override
    {
        if (!child)
        {
            return E_POINTER;
        }
        VariantInit(child);
        auto owner = Owner();
        if (!owner)
        {
            return CO_E_OBJNOTCONNECTED;
        }
        POINT point{x, y};
        ScreenToClient(window_, &point);
        auto elements = owner->Elements();
        if (!PtInRect(&elements.front().bounds, point))
        {
            return S_FALSE;
        }
        child->vt = VT_I4;
        child->lVal = CHILDID_SELF;
        for (std::size_t index = 1; index < elements.size(); ++index)
        {
            if (PtInRect(&elements[index].bounds, point))
            {
                child->lVal = static_cast<long>(index);
                break;
            }
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE accDoDefaultAction(VARIANT child) override
    {
        auto element = Find(child);
        if (!element)
        {
            return E_INVALIDARG;
        }
        if (element->defaultAction.empty())
        {
            return DISP_E_MEMBERNOTFOUND;
        }
        // Let the accessibility call return before the part's command can
        // destroy its window.
        PostMessageW(window_, WM_COMMAND, static_cast<WPARAM>(child.lVal), 0);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE put_accName(VARIANT, BSTR) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE put_accValue(VARIANT, BSTR) override { return E_NOTIMPL; }

    HRESULT STDMETHODCALLTYPE QueryService(REFGUID service, REFIID iid, void** object) override
    {
        if (!object)
        {
            return E_POINTER;
        }
        *object = nullptr;
        return service == __uuidof(IAccessibleEx) ? QueryInterface(iid, object) : E_NOINTERFACE;
    }

    HRESULT STDMETHODCALLTYPE GetObjectForChild(long child, IAccessibleEx** object) override
    {
        if (!object)
        {
            return E_POINTER;
        }
        *object = nullptr;
        if (parent_ || child == CHILDID_SELF || !Find(child))
        {
            return E_INVALIDARG;
        }
        auto element = Microsoft::WRL::Make<Provider>(Microsoft::WRL::ComPtr<Provider>(this), child);
        if (!element)
        {
            return E_OUTOFMEMORY;
        }
        *object = element.Detach();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetIAccessiblePair(IAccessible** accessible, long* child) override
    {
        if (!accessible || !child)
        {
            return E_POINTER;
        }
        *accessible = parent_ ? static_cast<IAccessible*>(parent_.Get()) : static_cast<IAccessible*>(this);
        (*accessible)->AddRef();
        *child = child_;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetRuntimeId(SAFEARRAY** id) override
    {
        if (!id)
        {
            return E_POINTER;
        }
        // Unique within the window, as UI Automation requires.
        *id = SafeArrayCreateVector(VT_I4, 0, 2);
        if (!*id)
        {
            return E_OUTOFMEMORY;
        }
        LONG index = 0;
        int part = UiaAppendRuntimeId;
        SafeArrayPutElement(*id, &index, &part);
        index = 1;
        part = child_;
        SafeArrayPutElement(*id, &index, &part);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE ConvertReturnedElement(IRawElementProviderSimple*, IAccessibleEx** object) override
    {
        if (object)
        {
            *object = nullptr;
        }
        return E_NOTIMPL;
    }

    HRESULT STDMETHODCALLTYPE get_ProviderOptions(ProviderOptions* options) override
    {
        if (!options)
        {
            return E_POINTER;
        }
        *options = ProviderOptions_ServerSideProvider;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetPatternProvider(PATTERNID, IUnknown** pattern) override
    {
        if (!pattern)
        {
            return E_POINTER;
        }
        *pattern = nullptr;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetPropertyValue(PROPERTYID property, VARIANT* value) override
    {
        if (!value)
        {
            return E_POINTER;
        }
        VariantInit(value);
        auto element = Find(child_);
        if (!element)
        {
            return UIA_E_ELEMENTNOTAVAILABLE;
        }
        // Every other property comes from IAccessible.
        if (property == UIA_AutomationIdPropertyId && !element->automationId.empty())
        {
            value->bstrVal = SysAllocString(element->automationId.c_str());
            if (!value->bstrVal)
            {
                return E_OUTOFMEMORY;
            }
            value->vt = VT_BSTR;
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE get_HostRawElementProvider(IRawElementProviderSimple** host) override
    {
        if (!host)
        {
            return E_POINTER;
        }
        *host = nullptr;
        return S_OK;
    }

private:
    Source* Owner() const { return parent_ ? parent_->source_ : source_; }
    std::optional<Element> Find(long child) const
    {
        auto owner = Owner();
        if (!owner || child < CHILDID_SELF)
        {
            return std::nullopt;
        }
        auto elements = owner->Elements();
        if (static_cast<std::size_t>(child) >= elements.size())
        {
            return std::nullopt;
        }
        return std::move(elements[child]);
    }
    std::optional<Element> Find(VARIANT child) const
    {
        return child.vt == VT_I4 ? Find(child.lVal) : std::nullopt;
    }
    HRESULT Number(VARIANT child, VARIANT* number, long Element::* field) const
    {
        if (!number)
        {
            return E_POINTER;
        }
        VariantInit(number);
        auto element = Find(child);
        if (!element)
        {
            return E_INVALIDARG;
        }
        number->vt = VT_I4;
        number->lVal = (*element).*field;
        return S_OK;
    }
    static HRESULT Text(std::wstring const& text, BSTR* result)
    {
        if (text.empty())
        {
            return Empty(result);
        }
        if (!result)
        {
            return E_POINTER;
        }
        *result = SysAllocString(text.c_str());
        return *result ? S_OK : E_OUTOFMEMORY;
    }
    static HRESULT Empty(BSTR* text)
    {
        if (!text)
        {
            return E_POINTER;
        }
        *text = nullptr;
        return S_FALSE;
    }
    static HRESULT Missing(BSTR* text)
    {
        if (text)
        {
            *text = nullptr;
        }
        return text ? E_INVALIDARG : E_POINTER;
    }
    // Null once the window is destroyed; a child's comes from its parent.
    Source* source_ = nullptr;
    HWND window_;
    Microsoft::WRL::ComPtr<IAccessible> standard_;
    Microsoft::WRL::ComPtr<Provider> parent_;
    long child_ = CHILDID_SELF;
};

Accessibility::Accessibility(Source& source) : source_(source) {}

Accessibility::~Accessibility()
{
    Disconnect();
}

LRESULT Accessibility::Serve(HWND window, WPARAM first)
{
    if (!provider_)
    {
        provider_ = Microsoft::WRL::Make<Provider>(source_, window).Detach();
    }
    return provider_ ? LresultFromObject(IID_IAccessible, first, static_cast<IAccessible*>(provider_)) : 0;
}

void Accessibility::Disconnect()
{
    if (provider_)
    {
        provider_->Disconnect();
        provider_->Release();
        provider_ = nullptr;
    }
}
}
