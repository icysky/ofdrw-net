namespace Ofd.Core.Action;

/// <summary>动作类型结构（图 73）：事件类型 + 动作实体，可选启动区域。</summary>
public class CT_Action : OFDElement
{
    public CT_Action(Dom.DomElement proxy) : base(proxy) { }

    public CT_Action() : base("Action") { }

    public CT_Action(EventType type, IOFDAction action) : this()
    {
        SetEvent(type).SetAction(action);
    }

    /// <summary>【必选属性】设置 事件类型（表 52）。</summary>
    public CT_Action SetEvent(EventType eventType) => (CT_Action)AddAttribute("Event", eventType.ToString());

    /// <summary>【必选属性】获取 事件类型，未知抛异常。</summary>
    public EventType GetEvent() => EventTypeExtensions.GetInstance(AttributeValue("Event"));

    // TODO(P1-path): SetRegion/GetRegion（启动区域 CT_Region，依赖路径体系 graph.tight.method）

    /// <summary>【必选】设置 动作（先移除已有五类动作元素再追加）。</summary>
    public CT_Action SetAction(IOFDAction action)
    {
        RemoveOFDElemByNames("URI", "Sound", "GotoA", "Movie", "Goto");
        Add((OFDElement)action);
        return this;
    }

    /// <summary>【必选】获取 动作实体（按元素名工厂分派）。</summary>
    public IOFDAction GetAction()
    {
        var elements = Elements();
        if (elements.Count == 0)
            throw new InvalidOperationException("错误的Action结构，没有任何子节点");
        return OFDActionFactory.GetInstance(elements[0]);
    }
}
