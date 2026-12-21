// Copyright (c) Arash Khatami
// Distributed under the MIT license. See the LICENSE file in the project root for more information.
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;

namespace PrimalEditor.Utilities;

interface IUndoRedo
{
    string Name { get; }
    void Undo();
    void Redo();
}

class UndoRedoAction(string name) : IUndoRedo
{
    private readonly Action _undoAction;
    private readonly Action _redoAction;

    public string Name { get; } = name;

    public void Redo() => _redoAction();

    public void Undo() => _undoAction();

    public UndoRedoAction(Action undo, Action redo, string name)
        : this(name)
    {
        Debug.Assert(undo != null && redo != null);
        _undoAction = undo;
        _redoAction = redo;
    }

    public UndoRedoAction(string property, object instance, object undoValue, object redoValue, string name) :
        this(
            () => instance.GetType().GetProperty(property).SetValue(instance, undoValue),
            () => instance.GetType().GetProperty(property).SetValue(instance, redoValue),
            name)
    { }

}

class UndoRedo
{
    private bool _enableAdd = true;
    private readonly ObservableCollection<IUndoRedo> _redoList = [];
    private readonly ObservableCollection<IUndoRedo> _undoList = [];
    public ReadOnlyObservableCollection<IUndoRedo> RedoList { get; }
    public ReadOnlyObservableCollection<IUndoRedo> UndoList { get; }

    public void Reset()
    {
        _redoList.Clear();
        _undoList.Clear();
        _enableAdd = true;
    }

    public void Add(IUndoRedo cmd)
    {
        if (_enableAdd)
        {
            _undoList.Add(cmd);
            _redoList.Clear();
        }
    }

    public void Undo()
    {
        if (_undoList.Count != 0)
        {
            var cmd = _undoList.Last();
            _undoList.RemoveAt(_undoList.Count - 1);
            _enableAdd = false;
            try
            {
                cmd.Undo();
                _enableAdd = true;
                _redoList.Insert(0, cmd);
            }
            catch
            {
                Logger.Log(MessageType.Error, $"UndoRedo: Undo failed for command '{cmd.Name}'");
                _enableAdd = true;
                // NOTE: bad undo command should not be added to redo list, because it's
                // likely to fail again and again, so we just discard it.
            }
        }
    }

    public void Redo()
    {
        if (_redoList.Count != 0)
        {
            var cmd = _redoList.First();
            _redoList.RemoveAt(0);
            _enableAdd = false;
            try
            {
                cmd.Redo();
                _enableAdd = true;
                _undoList.Add(cmd);
            }
            catch
            {
                Logger.Log(MessageType.Error, $"UndoRedo: Redo failed for command '{cmd.Name}'");
                _enableAdd = true;
                // NOTE: bad redo command should not be added to undo list, because it's
                // likely to fail again and again, so we just discard it.
            }
        }
    }

    public UndoRedo()
    {
        RedoList = new ReadOnlyObservableCollection<IUndoRedo>(_redoList);
        UndoList = new ReadOnlyObservableCollection<IUndoRedo>(_undoList);
    }
}
